using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    // Trees and rocks exported from the Blender review scene (Tools/export_puncak_flora.py).
    // Cosmetic only: Recoil does not know about them, so units drive through.
    internal sealed class PuncakFlora : MonoBehaviour
    {
        private const float CellSize = 128f;
        private const int Batch = 1023;

        private sealed class Part
        {
            internal Mesh Mesh;
            internal RenderParams Params;
            internal readonly Dictionary<Vector2Int, List<Matrix4x4>> Cells = new();
            internal readonly Dictionary<Vector2Int, Matrix4x4[]> Packed = new();
        }

        private readonly List<Part> parts = new();
        private readonly List<Object> owned = new();
        private readonly Dictionary<Vector2Int, Bounds> cellBounds = new();
        private readonly Plane[] planes = new Plane[6];
        private readonly Matrix4x4[] scratch = new Matrix4x4[Batch];
        private GalanganPathTest terrain;

        internal int Instances { get; private set; }

        internal static PuncakFlora Attach(GalanganPathTest terrain, string folder)
        {
            var source = Resources.Load<TextAsset>(folder + "Flora");
            if (source == null) return null;
            var flora = terrain.gameObject.AddComponent<PuncakFlora>();
            flora.terrain = terrain;
            flora.Read(source.bytes, folder + "Flora/");
            return flora;
        }

        private void Read(byte[] data, string textures)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var wind = Resources.Load<Shader>(MapKit.Folder + "FloraWind");
            if (wind != null && !wind.isSupported) wind = null;
            var cache = new Dictionary<string, Texture2D>();
            using var reader = new BinaryReader(new MemoryStream(data));
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "FLR1") throw new InvalidDataException("Flora.bytes");
            int prototypes = reader.ReadInt32();
            Matrix4x4 root = transform.localToWorldMatrix;
            for (int p = 0; p < prototypes; p++)
            {
                string name = Text(reader);
                bool sways = wind != null && !name.StartsWith("Batu", System.StringComparison.OrdinalIgnoreCase);
                bool isTajuk = name.IndexOf("Tajuk", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isKanopi = name.IndexOf("Kanopi", System.StringComparison.OrdinalIgnoreCase) >= 0;
                int partCount = reader.ReadInt32();
                var made = new List<Part>();
                for (int i = 0; i < partCount; i++)
                {
                    string texture = Text(reader);
                    var color = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    int flags = reader.ReadInt32();
                    float smoothness = reader.ReadSingle();
                    int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
                    var vertices = new Vector3[vertexCount];
                    var normals = new Vector3[vertexCount];
                    var uvs = new Vector2[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                    {
                        vertices[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        normals[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        uvs[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    }
                    var indices = new int[indexCount];
                    for (int k = 0; k < indexCount; k++) indices[k] = reader.ReadInt32();
                    var mesh = new Mesh { name = $"{name} {i}" };
                    if (vertexCount > 65535) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.SetVertices(vertices);
                    if ((flags & 2) != 0) Foliage.CrownNormals(vertices, normals);
                    mesh.SetNormals(normals);
                    mesh.SetUVs(0, uvs);
                    mesh.SetTriangles(indices, 0);
                    mesh.RecalculateBounds();
                    owned.Add(mesh);

                    var material = new Material(sways ? wind : lit) { name = name, enableInstancing = true };
                    // Blender colours are linear; Unity converts colour properties from sRGB.
                    material.SetColor("_BaseColor", color.gamma);
                    material.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
                    if (sways)
                    {
                        bool canopy = (flags & 2) != 0 || isKanopi;
                        material.SetFloat("_WindAmp", .30f);
                        material.SetFloat("_FlutterAmp", canopy ? .055f : isTajuk ? .030f : 0f);
                    }
                    if (texture.Length > 0)
                    {
                        if (!cache.TryGetValue(texture, out var map)) cache[texture] = map = Resources.Load<Texture2D>(textures + texture);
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
                    made.Add(new Part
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
                int count = reader.ReadInt32();
                for (int n = 0; n < count; n++)
                {
                    var m = Matrix4x4.identity;
                    for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 4; c++)
                        m[r, c] = reader.ReadSingle();
                    m = root * m;
                    Vector3 position = m.GetColumn(3);
                    var cell = new Vector2Int(Mathf.FloorToInt(position.x / CellSize), Mathf.FloorToInt(position.z / CellSize));
                    foreach (var part in made)
                    {
                        if (!part.Cells.TryGetValue(cell, out var list)) part.Cells[cell] = list = new List<Matrix4x4>();
                        list.Add(m);
                    }
                    var bounds = new Bounds(position, Vector3.one * 24f);
                    if (cellBounds.TryGetValue(cell, out var old)) bounds.Encapsulate(old);
                    cellBounds[cell] = bounds;
                }
                Instances += count;
                foreach (var part in made)
                {
                    foreach (var pair in part.Cells) part.Packed[pair.Key] = pair.Value.ToArray();
                    part.Cells.Clear();
                }
                parts.AddRange(made);
            }
        }

        private static string Text(BinaryReader reader) => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));

        private void LateUpdate()
        {
            var view = terrain != null ? terrain.View : Camera.main;
            if (view == null) return;
            GeometryUtility.CalculateFrustumPlanes(view, planes);
            // Shadows from trees just outside the view still land inside it.
            for (int i = 0; i < 6; i++) planes[i].distance += 30f;
            foreach (var part in parts)
            foreach (var pair in part.Packed)
            {
                if (!GeometryUtility.TestPlanesAABB(planes, cellBounds[pair.Key])) continue;
                var all = pair.Value;
                for (int start = 0; start < all.Length; start += Batch)
                {
                    int n = Mathf.Min(Batch, all.Length - start);
                    System.Array.Copy(all, start, scratch, 0, n);
                    Graphics.RenderMeshInstanced(part.Params, part.Mesh, 0, scratch, n);
                }
            }
        }

        private void OnDestroy()
        {
            foreach (var item in owned) Destroy(item);
            owned.Clear();
            parts.Clear();
        }
    }
}
