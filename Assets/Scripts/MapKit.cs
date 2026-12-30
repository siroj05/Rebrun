using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    // The map-editor kit exported from Blender (Tools/kit_peta.py): 8 ground layers, flora prototypes.
    internal static class MapKit
    {
        internal const string Folder = "MapKit/";
        internal const string CinderReachKey = "cinderreach";
        internal static bool LargeMap(string key) => key == SunderingPassKey || key == CinderReachKey;
        internal const string SunderingPassKey = "sunderingpass";
        internal const int LayerCount = 8;
        internal const int CliffLayer = 6, RoadLayer = 3;

        [Serializable] internal sealed class Layer
        {
            public int index, triplanar;
            public string name, color, normal;
            public float size, angle, rough, normalScale;
            public float[] target, tint, mean;
            public float contrast = 1f;
        }
        [Serializable] internal sealed class Flora
        {
            public string name, kind;
            public float block, scaleMin, scaleMax, sink, spacing;
            public int triangles;
        }
        [Serializable] private sealed class Catalog { public Layer[] layers; public Flora[] flora; }

        private static Catalog catalog;

        internal static bool Available => Load() != null;
        internal static Layer[] Layers => Load()?.layers ?? Array.Empty<Layer>();
        internal static Flora[] FloraTypes => Load()?.flora ?? Array.Empty<Flora>();

        private static Catalog Load()
        {
            if (catalog != null) return catalog;
            var source = Resources.Load<TextAsset>(Folder + "Layers");
            if (source == null) return null;
            catalog = JsonUtility.FromJson<Catalog>(source.text);
            return catalog;
        }

        internal static int FloraIndex(string name) => Array.FindIndex(FloraTypes, f => f.name == name);

        // The layer's average colour in the game light (linear), for swatches and the Recoil ground image.
        internal static Color LayerColor(int index)
        {
            var target = Layers[index].target;
            return new Color(target[0], target[1], target[2]);
        }

        internal static void SetTerrainStyle(Material material, string mapKey)
        {
            if (material.HasProperty("_SunderingSand"))
                material.SetFloat("_SunderingSand", mapKey == SunderingPassKey ? 1f : 0f);
        }

        internal static Material TerrainMaterial(Texture splat1, Texture splat2, string mapKey)
        {
            if (Battlefield.Has(mapKey) && Battlefield.Ground(splat1, splat2, mapKey) is { } ground) return ground;
            var shader = Resources.Load<Shader>(Folder + "MapTerrain");
            if (shader == null || !shader.isSupported || Layers.Length != LayerCount) return null;
            var material = new Material(shader) { name = "Map terrain" };
            SetTerrainStyle(material, mapKey);
            material.SetTexture("_Splat1", splat1);
            material.SetTexture("_Splat2", splat2);
            foreach (var layer in Layers)
            {
                string id = "_L" + layer.index;
                material.SetTexture(id, Resources.Load<Texture2D>(Folder + "Layers/" + layer.color));
                material.SetTexture(id + "N", Resources.Load<Texture2D>(Folder + "Layers/" + layer.normal));
                material.SetVector(id + "P", new Vector4(layer.size, layer.angle, layer.normalScale, layer.triplanar));
                material.SetVector(id + "T", new Vector4(layer.tint[0], layer.tint[1], layer.tint[2], 1f - layer.rough));
                material.SetVector(id + "C", new Vector4(layer.target[0], layer.target[1], layer.target[2],
                    layer.contrast > 0f ? layer.contrast : 1f));
            }
            material.SetVector("_Cliff", new Vector4(1, CliffLayer, .93f, .85f));
            return material;
        }
    }

    // Terrain meshes built straight from the 2 m height grid, 64 x 64 quads per chunk.
    internal sealed class MapTerrainChunks
    {
        internal const int Quads = 64;
        private readonly int width, depth, grid, columns, rows, chunksX, chunksZ;
        private readonly float[] heights;
        private readonly Mesh[] meshes;
        private readonly MeshCollider[] colliders;
        private readonly GameObject root;
        private readonly Vector3[] vertices = new Vector3[(Quads + 1) * (Quads + 1)];
        private readonly Vector3[] normals = new Vector3[(Quads + 1) * (Quads + 1)];

        internal IReadOnlyList<MeshCollider> Colliders => colliders;
        internal GameObject Root => root;
        internal IReadOnlyList<Mesh> Meshes => meshes;

        internal MapTerrainChunks(Transform parent, int width, int depth, int grid, float[] heights, Material material,
            bool withColliders)
        {
            (this.width, this.depth, this.grid, this.heights) = (width, depth, grid, heights);
            columns = width / grid + 1;
            rows = depth / grid + 1;
            chunksX = Mathf.CeilToInt((columns - 1) / (float)Quads);
            chunksZ = Mathf.CeilToInt((rows - 1) / (float)Quads);
            root = new GameObject("Map terrain");
            root.transform.SetParent(parent, false);
            meshes = new Mesh[chunksX * chunksZ];
            if (withColliders) colliders = new MeshCollider[meshes.Length];
            for (int cz = 0; cz < chunksZ; cz++)
            for (int cx = 0; cx < chunksX; cx++)
            {
                int index = cz * chunksX + cx;
                var item = new GameObject($"Medan {cx}_{cz}");
                item.transform.SetParent(root.transform, false);
                var mesh = new Mesh { name = item.name };
                mesh.MarkDynamic();
                meshes[index] = mesh;
                Fill(cx, cz, true);
                item.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = item.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                if (withColliders) (colliders[index] = item.AddComponent<MeshCollider>()).sharedMesh = mesh;
            }
        }

        private int ChunkColumns(int cx) => Mathf.Min(Quads, columns - 1 - cx * Quads) + 1;
        private int ChunkRows(int cz) => Mathf.Min(Quads, rows - 1 - cz * Quads) + 1;

        private float H(int c, int r) => heights[Mathf.Clamp(r, 0, rows - 1) * columns + Mathf.Clamp(c, 0, columns - 1)];

        // Central differences, one-sided at the map edge (numpy.gradient, as in make_puncak.py).
        private Vector3 Normal(int c, int r)
        {
            float dx = (H(c + 1, r) - H(c - 1, r)) / (grid * (c == 0 || c == columns - 1 ? 1f : 2f));
            float dz = (H(c, r + 1) - H(c, r - 1)) / (grid * (r == 0 || r == rows - 1 ? 1f : 2f));
            return new Vector3(-dx, 1f, -dz).normalized;
        }

        private void Fill(int cx, int cz, bool topology)
        {
            int sc = ChunkColumns(cx), sr = ChunkRows(cz);
            int c0 = cx * Quads, r0 = cz * Quads;
            int count = sc * sr;
            var positions = count == vertices.Length ? vertices : new Vector3[count];
            var normal = count == normals.Length ? normals : new Vector3[count];
            for (int r = 0; r < sr; r++)
            for (int c = 0; c < sc; c++)
            {
                int gc = c0 + c, gr = r0 + r;
                float x = gc * grid - width * .5f, z = gr * grid - depth * .5f;
                positions[r * sc + c] = new Vector3(x, heights[gr * columns + gc], z);
                normal[r * sc + c] = Normal(gc, gr);
            }
            var mesh = meshes[cz * chunksX + cx];
            mesh.SetVertices(positions, 0, count);
            mesh.SetNormals(normal, 0, count);
            if (topology)
            {
                var uv = new Vector2[count];
                for (int i = 0; i < count; i++)
                    uv[i] = new Vector2(positions[i].x / width + .5f, positions[i].z / depth + .5f);
                mesh.SetUVs(0, uv);
                var indices = new int[(sc - 1) * (sr - 1) * 6];
                int k = 0;
                for (int r = 0; r < sr - 1; r++)
                for (int c = 0; c < sc - 1; c++)
                {
                    int a = r * sc + c, b = a + sc;
                    // Same southwest-to-northeast split as GalanganPathTest.HeightAt.
                    indices[k++] = a; indices[k++] = b + 1; indices[k++] = a + 1;
                    indices[k++] = a; indices[k++] = b; indices[k++] = b + 1;
                }
                mesh.SetTriangles(indices, 0);
            }
            mesh.RecalculateBounds();
        }

        // Vertex index range (inclusive) whose heights changed. Normals reach one vertex further, and a
        // vertex on a chunk border belongs to both chunks.
        internal void Rebuild(int c0, int r0, int c1, int r1)
        {
            int a = Mathf.Max(0, Mathf.FloorToInt((c0 - 2) / (float)Quads)), b = Mathf.Min(chunksX - 1, (c1 + 1) / Quads);
            int d = Mathf.Max(0, Mathf.FloorToInt((r0 - 2) / (float)Quads)), e = Mathf.Min(chunksZ - 1, (r1 + 1) / Quads);
            for (int cz = d; cz <= e; cz++)
            for (int cx = a; cx <= b; cx++)
            {
                Fill(cx, cz, false);
                if (colliders == null) continue;
                var collider = colliders[cz * chunksX + cx];
                collider.sharedMesh = null;
                collider.sharedMesh = meshes[cz * chunksX + cx];
            }
        }

        // During a match (BuildingGround): only the vertices from c0, r0 to c1, r1 (inclusive) changed height. Their colliders keep
        // the old shape until Cook, because cooking one takes milliseconds.
        internal void Reshape(int c0, int r0, int c1, int r1)
        {
            // The normals next to them change too, and a vertex on a chunk border belongs to both chunks.
            (c0, r0, c1, r1) = (Mathf.Max(0, c0 - 1), Mathf.Max(0, r0 - 1), Mathf.Min(columns - 1, c1 + 1), Mathf.Min(rows - 1, r1 + 1));
            foreach (int index in Touched(c0, r0, c1, r1))
            {
                int cx = index % chunksX, cz = index / chunksX, west = cx * Quads, south = cz * Quads, sc = ChunkColumns(cx);
                int waiting = cooking.FindIndex(job => job.Index == index);
                if (waiting >= 0) { cooking[waiting].Job.Complete(); cooking.RemoveAt(waiting); }
                var mesh = meshes[index];
                mesh.GetVertices(someVertices);
                mesh.GetNormals(someNormals);
                for (int r = Mathf.Max(r0, south); r <= Mathf.Min(r1, south + ChunkRows(cz) - 1); r++)
                for (int c = Mathf.Max(c0, west); c <= Mathf.Min(c1, west + sc - 1); c++)
                {
                    int i = (r - south) * sc + c - west;
                    var p = someVertices[i];
                    p.y = heights[r * columns + c];
                    someVertices[i] = p;
                    someNormals[i] = Normal(c, r);
                }
                mesh.SetVertices(someVertices);
                mesh.SetNormals(someNormals);
                mesh.RecalculateBounds();
            }
        }

        private readonly List<Vector3> someVertices = new(), someNormals = new();
        private readonly List<int> touched = new();
        private List<int> Touched(int c0, int r0, int c1, int r1)
        {
            touched.Clear();
            for (int cz = Mathf.Max(0, r0 - 1) / Quads; cz <= Mathf.Min(chunksZ - 1, r1 / Quads); cz++)
            for (int cx = Mathf.Max(0, c0 - 1) / Quads; cx <= Mathf.Min(chunksX - 1, c1 / Quads); cx++)
                touched.Add(cz * chunksX + cx);
            return touched;
        }

        private struct CookJob : IJob
        {
            public EntityId Mesh;
            public void Execute() => Physics.BakeMesh(Mesh, false);
        }
        private readonly List<(int Index, JobHandle Job)> cooking = new();

        // Brings the colliders of these vertices up to date on a worker thread; TakeCooked hands them over when they are ready.
        internal void Cook(int c0, int r0, int c1, int r1)
        {
            if (colliders == null) return;
            foreach (int index in Touched(c0, r0, c1, r1))
                if (!cooking.Exists(job => job.Index == index))
                    cooking.Add((index, new CookJob { Mesh = meshes[index].GetEntityId() }.Schedule()));
            JobHandle.ScheduleBatchedJobs();
        }

        internal void TakeCooked()
        {
            for (int i = cooking.Count - 1; i >= 0; i--)
                if (cooking[i].Job.IsCompleted) Take(i);
        }

        private void Take(int i)
        {
            cooking[i].Job.Complete();
            var collider = colliders[cooking[i].Index];
            collider.sharedMesh = null;
            collider.sharedMesh = meshes[cooking[i].Index];
            cooking.RemoveAt(i);
        }

        // Squares (their west column and south row) that are not drawn: the hatch over a shaft is open there. They move to a second
        // submesh, for which the renderer has no material. The colliders keep them.
        private readonly HashSet<int> open = new();
        private readonly List<int> shown = new(), hidden = new();
        internal void Open(IReadOnlyList<(int Column, int Row)> squares, bool isOpen)
        {
            touched.Clear();
            foreach (var (c, r) in squares)
            {
                if (c < 0 || r < 0 || c >= columns - 1 || r >= rows - 1) continue;
                if (isOpen ? !open.Add(r * columns + c) : !open.Remove(r * columns + c)) continue;
                int index = r / Quads * chunksX + c / Quads;
                if (!touched.Contains(index)) touched.Add(index);
            }
            foreach (int index in touched)
            {
                // Its collider is cooked from the mesh, on another thread.
                int waiting = cooking.FindIndex(job => job.Index == index);
                if (waiting >= 0) Take(waiting);
                int cx = index % chunksX, cz = index / chunksX, sc = ChunkColumns(cx), sr = ChunkRows(cz);
                shown.Clear();
                hidden.Clear();
                for (int r = 0; r < sr - 1; r++)
                for (int c = 0; c < sc - 1; c++)
                {
                    int a = r * sc + c, b = a + sc;
                    var list = open.Contains((cz * Quads + r) * columns + cx * Quads + c) ? hidden : shown;
                    // The same two triangles as in Fill.
                    list.Add(a); list.Add(b + 1); list.Add(a + 1);
                    list.Add(a); list.Add(b); list.Add(b + 1);
                }
                var mesh = meshes[index];
                mesh.subMeshCount = hidden.Count > 0 ? 2 : 1;
                mesh.SetTriangles(shown, 0);
                if (hidden.Count > 0) mesh.SetTriangles(hidden, 1);
                mesh.RecalculateBounds();
            }
        }
        internal int TestOpen => open.Count;

        // Before the meshes go away.
        internal void StopCooking()
        {
            foreach (var (_, job) in cooking) job.Complete();
            cooking.Clear();
        }

        internal void Destroy()
        {
            StopCooking();
            foreach (var mesh in meshes) UnityEngine.Object.Destroy(mesh);
            UnityEngine.Object.Destroy(root);
        }
    }

    internal struct FloraInstance
    {
        public int Type;
        public float X, Z, Lift;
        public Quaternion Rotation;
        public float Scale, ScaleY, ScaleZ;

        // Instances.bytes: "FLI1", u32 names, names, u32 count, count x (u32 type, x, z, lift, quaternion xyzw, scale xyz).
        internal static List<FloraInstance> Read(byte[] data, out int skipped)
        {
            skipped = 0;
            var list = new List<FloraInstance>();
            using var reader = new BinaryReader(new MemoryStream(data));
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "FLI1") throw new InvalidDataException("Instances.bytes");
            int names = reader.ReadInt32();
            var map = new int[names];
            for (int i = 0; i < names; i++)
                map[i] = MapKit.FloraIndex(Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32())));
            int count = reader.ReadInt32();
            list.Capacity = count;
            for (int i = 0; i < count; i++)
            {
                int type = reader.ReadInt32();
                var item = new FloraInstance
                {
                    X = reader.ReadSingle(), Z = reader.ReadSingle(), Lift = reader.ReadSingle(),
                    Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Scale = reader.ReadSingle(), ScaleY = reader.ReadSingle(), ScaleZ = reader.ReadSingle(),
                };
                if (type < 0 || type >= names || map[type] < 0) { skipped++; continue; }
                item.Type = map[type];
                list.Add(item);
            }
            return list;
        }

        internal static byte[] Write(IReadOnlyList<FloraInstance> items)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("FLI1"));
            var types = MapKit.FloraTypes;
            writer.Write(types.Length);
            foreach (var type in types)
            {
                byte[] name = Encoding.UTF8.GetBytes(type.name);
                writer.Write(name.Length);
                writer.Write(name);
            }
            writer.Write(items.Count);
            foreach (var item in items)
            {
                writer.Write(item.Type);
                writer.Write(item.X); writer.Write(item.Z); writer.Write(item.Lift);
                writer.Write(item.Rotation.x); writer.Write(item.Rotation.y); writer.Write(item.Rotation.z); writer.Write(item.Rotation.w);
                writer.Write(item.Scale); writer.Write(item.ScaleY); writer.Write(item.ScaleZ);
            }
            writer.Flush();
            return stream.ToArray();
        }
    }

    // Draws kit flora with GPU instancing, grouped in 128 m cells and frustum culled.
    /// <summary>
    /// Leaf cards from Blender face every way (most spruce cards face down) and URP Lit does not flip the
    /// normal of back faces, so double-sided crowns got almost no sun and read black. Shade a crown as one
    /// soft volume instead: normals point out from the trunk axis and tilt up towards the top.
    /// </summary>
    internal static class Foliage
    {
        internal static void CrownNormals(Vector3[] positions, Vector3[] normals)
        {
            if (positions.Length == 0) return;
            float low = float.MaxValue, high = float.MinValue;
            foreach (var p in positions) (low, high) = (Mathf.Min(low, p.y), Mathf.Max(high, p.y));
            float span = Mathf.Max(.01f, high - low);
            for (int v = 0; v < positions.Length; v++)
            {
                var p = positions[v];
                var side = new Vector2(p.x, p.z);
                side = side.sqrMagnitude > 1e-6f ? side.normalized : Vector2.zero;
                float t = (p.y - low) / span;
                normals[v] = new Vector3(side.x * .85f, .45f + .55f * t, side.y * .85f).normalized;
            }
        }
    }

    internal sealed class FloraRenderer : MonoBehaviour
    {
        private const float CellSize = 128f;
        private const int Batch = 1023;

        private sealed class Part { internal Mesh Mesh; internal RenderParams Params; }
        private sealed class Cell
        {
            internal Bounds Bounds;
            internal readonly List<Matrix4x4>[] ByType;
            internal readonly List<float>[] Lifts;   // height of each plant above the ground, for Reseat
            internal Matrix4x4[][] Packed;
            internal Cell(int types) { ByType = new List<Matrix4x4>[types]; Lifts = new List<float>[types]; Packed = new Matrix4x4[types][]; }
        }

        private static readonly List<Part>[] NoParts = Array.Empty<List<Part>>();
        private List<Part>[] types = NoParts;
        private readonly List<UnityEngine.Object> owned = new();
        private readonly Dictionary<Vector2Int, Cell> cells = new();
        private readonly Plane[] planes = new Plane[6];
        private readonly Matrix4x4[] scratch = new Matrix4x4[Batch];
        private Func<float, float, float> height;
        private Func<Camera> view;
        private IReadOnlyList<FloraInstance> source;
        private readonly List<Rect> cleared = new();   // ground under buildings
        private bool dirty;

        internal bool Visible { get; set; } = true;
        internal int Count => source?.Count ?? 0;

        internal static FloraRenderer Attach(GameObject host, IReadOnlyList<FloraInstance> instances,
            Func<float, float, float> height, Func<Camera> view)
        {
            var renderer = host.AddComponent<FloraRenderer>();
            renderer.height = height;
            renderer.view = view;
            renderer.LoadKit();
            renderer.SetInstances(instances);
            return renderer;
        }

        internal void SetInstances(IReadOnlyList<FloraInstance> instances)
        {
            source = instances;
            dirty = true;
        }

        internal void MarkDirty() => dirty = true;

        private void LoadKit()
        {
            var data = Resources.Load<TextAsset>(MapKit.Folder + "FloraKit");
            if (data == null) return;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var wind = Resources.Load<Shader>(MapKit.Folder + "FloraWind");
            if (wind != null && !wind.isSupported) wind = null;
            var cache = new Dictionary<string, Texture2D>();
            using var reader = new BinaryReader(new MemoryStream(data.bytes));
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "FKT1") throw new InvalidDataException("FloraKit.bytes");
            int count = reader.ReadInt32();
            var kit = MapKit.FloraTypes;
            types = new List<Part>[kit.Length];
            for (int t = 0; t < types.Length; t++) types[t] = new List<Part>();
            for (int p = 0; p < count; p++)
            {
                string name = Text(reader);
                int slot = MapKit.FloraIndex(name);
                int parts = reader.ReadInt32();
                for (int i = 0; i < parts; i++)
                {
                    string texture = Text(reader);
                    var color = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    int flags = reader.ReadInt32();
                    float smoothness = reader.ReadSingle();
                    int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
                    var positions = new Vector3[vertexCount];
                    var normals = new Vector3[vertexCount];
                    var uvs = new Vector2[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                    {
                        positions[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        normals[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        uvs[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    }
                    var indices = new int[indexCount];
                    for (int k = 0; k < indexCount; k++) indices[k] = reader.ReadInt32();
                    if (slot < 0) continue;
                    var mesh = new Mesh { name = $"{name} {i}" };
                    if (vertexCount > 65535) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.SetVertices(positions);
                    if ((flags & 2) != 0) Foliage.CrownNormals(positions, normals);
                    mesh.SetNormals(normals);
                    mesh.SetUVs(0, uvs);
                    mesh.SetTriangles(indices, 0);
                    mesh.RecalculateBounds();
                    owned.Add(mesh);
                    bool sways = wind != null && kit[slot].kind != "rock";
                    var material = new Material(sways ? wind : lit) { name = name, enableInstancing = true };
                    // Blender colours are linear; Unity converts colour properties from sRGB.
                    material.SetColor("_BaseColor", color.gamma);
                    material.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
                    if (sways)
                    {
                        bool canopy = (flags & 2) != 0;
                        bool crown = i > 0;
                        material.SetFloat("_WindAmp", kit[slot].kind == "bush" ? .16f : .30f);
                        material.SetFloat("_FlutterAmp", canopy ? .055f : crown ? .030f : 0f);
                    }
                    if (texture.Length > 0)
                    {
                        if (!cache.TryGetValue(texture, out var map))
                            cache[texture] = map = Resources.Load<Texture2D>(MapKit.Folder + "Flora/" + texture);
                        if (map != null) material.SetTexture("_BaseMap", map);
                    }
                    if ((flags & 1) != 0)
                    {
                        material.SetFloat("_AlphaClip", 1);
                        material.SetFloat("_Cutoff", .42f);
                        material.EnableKeyword("_ALPHATEST_ON");
                    }
                    if ((flags & 2) != 0)
                    {
                        material.SetFloat("_Cull", (float)CullMode.Off);
                        material.doubleSidedGI = true;
                    }
                    owned.Add(material);
                    types[slot].Add(new Part
                    {
                        Mesh = mesh,
                        Params = new RenderParams(material)
                        {
                            shadowCastingMode = ShadowCastingMode.On,
                            receiveShadows = true,
                            worldBounds = new Bounds(Vector3.zero, Vector3.one * 4096),
                        },
                    });
                }
            }
        }

        private static string Text(BinaryReader reader) => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));

        internal static Matrix4x4 Matrix(in FloraInstance item, float ground) =>
            Matrix4x4.TRS(new Vector3(item.X, ground + item.Lift, item.Z), item.Rotation,
                new Vector3(item.Scale, item.ScaleY, item.ScaleZ));

        private void Rebuild()
        {
            dirty = false;
            cells.Clear();
            if (source == null) return;
            foreach (var item in source)
            {
                if (item.Type < 0 || item.Type >= types.Length || Cleared(item.X, item.Z)) continue;
                var key = new Vector2Int(Mathf.FloorToInt(item.X / CellSize), Mathf.FloorToInt(item.Z / CellSize));
                if (!cells.TryGetValue(key, out var cell))
                {
                    cells[key] = cell = new Cell(types.Length);
                    cell.Bounds = new Bounds(new Vector3(item.X, 0, item.Z), Vector3.zero);
                }
                float ground = height(item.X, item.Z);
                (cell.ByType[item.Type] ??= new List<Matrix4x4>()).Add(Matrix(item, ground));
                (cell.Lifts[item.Type] ??= new List<float>()).Add(item.Lift);
                cell.Bounds.Encapsulate(new Bounds(new Vector3(item.X, ground + 10f, item.Z), new Vector3(16f, 34f, 16f)));
            }
            foreach (var cell in cells.Values)
                for (int t = 0; t < cell.ByType.Length; t++)
                    cell.Packed[t] = cell.ByType[t]?.ToArray();
        }

        private IEnumerable<Cell> CellsIn(Rect area)
        {
            for (int kx = Mathf.FloorToInt(area.xMin / CellSize); kx <= Mathf.FloorToInt(area.xMax / CellSize); kx++)
                for (int kz = Mathf.FloorToInt(area.yMin / CellSize); kz <= Mathf.FloorToInt(area.yMax / CellSize); kz++)
                    if (cells.TryGetValue(new Vector2Int(kx, kz), out var cell)) yield return cell;
        }

        private bool Cleared(float x, float z)
        {
            foreach (var area in cleared) if (area.Contains(new Vector2(x, z))) return true;
            return false;
        }

        // The ground inside this rectangle (x, z in metres) moved: its plants stand on it again.
        internal void Reseat(Rect area)
        {
            if (dirty) return;   // everything is placed anew this frame
            foreach (var cell in CellsIn(area))
                for (int t = 0; t < cell.Packed.Length; t++)
                {
                    var plants = cell.Packed[t];
                    if (plants == null) continue;
                    for (int i = 0; i < plants.Length; i++)
                        if (area.Contains(new Vector2(plants[i].m03, plants[i].m23)))
                            plants[i].m13 = height(plants[i].m03, plants[i].m23) + cell.Lifts[t][i];
                }
        }

        // A building stands on this rectangle: no tree or rock grows through its floor. Recoil has neither, so it allows the place.
        internal void Clear(Rect area)
        {
            cleared.Add(area);
            if (dirty) return;   // Rebuild leaves them out
            foreach (var cell in CellsIn(area))
                for (int t = 0; t < cell.Packed.Length; t++)
                {
                    var plants = cell.Packed[t];
                    if (plants == null || !plants.Any(p => area.Contains(new Vector2(p.m03, p.m23)))) continue;
                    var kept = Enumerable.Range(0, plants.Length).Where(i => !area.Contains(new Vector2(plants[i].m03, plants[i].m23))).ToArray();
                    var lifts = kept.Select(i => cell.Lifts[t][i]).ToArray();
                    cell.Packed[t] = kept.Select(i => plants[i]).ToArray();
                    cell.Lifts[t].Clear();
                    cell.Lifts[t].AddRange(lifts);
                }
        }

        internal int TestCount(Rect area) => CellsIn(area).Sum(cell =>
            cell.Packed.Sum(plants => plants?.Count(p => area.Contains(new Vector2(p.m03, p.m23))) ?? 0));

        private static readonly Unity.Profiling.ProfilerMarker MarkKit = new("RTS.Trees");

        private void LateUpdate()
        {
            using var marker = MarkKit.Auto();
            if (dirty) Rebuild();
            if (!Visible) return;
            var camera = view?.Invoke();
            if (camera == null) return;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            // Shadows from trees just outside the view still land inside it.
            for (int i = 0; i < 6; i++) planes[i].distance += 30f;
            foreach (var cell in cells.Values)
            {
                if (!GeometryUtility.TestPlanesAABB(planes, cell.Bounds)) continue;
                for (int t = 0; t < types.Length; t++)
                {
                    var all = cell.Packed[t];
                    if (all == null) continue;
                    foreach (var part in types[t])
                        for (int start = 0; start < all.Length; start += Batch)
                        {
                            int n = Mathf.Min(Batch, all.Length - start);
                            Array.Copy(all, start, scratch, 0, n);
                            Graphics.RenderMeshInstanced(part.Params, part.Mesh, 0, scratch, n);
                        }
                }
            }
        }

        private void OnDestroy()
        {
            foreach (var item in owned) Destroy(item);
            owned.Clear();
        }
    }
}
