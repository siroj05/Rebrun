using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Rts.Ui
{
    // One editor map on disk: Assets/Resources/PathTest/<key>/
    //   Map.json        heights (2 m grid), starts (team order), awal, iron, trees (Recoil blockers), title
    //   Splat1.png      layers 0-3 (RGBA), Splat2.png layers 4-7; row 0 of the image is the north edge
    //   Instances.bytes kit flora (FloraInstance.Write)
    //   Ground.jpg      flat colour composite for the Recoil map compiler
    // plus the menu preview RtsUi/Maps/<key>.jpg and the entry in RtsUi/Maps.json.
    internal sealed class MapDocument
    {
        internal const int Grid = 2;
        internal const float MinHeight = 0.5f, MaxHeight = 200f;

        internal string Key, Title;
        internal int Width, Depth, SplatPerMeter;
        internal int Columns => Width / Grid + 1;
        internal int Rows => Depth / Grid + 1;
        internal int SplatWidth => Width * SplatPerMeter;
        internal int SplatHeight => Depth * SplatPerMeter;
        internal float[] Heights;
        internal Color32[] Splat1, Splat2;
        internal readonly Vector2?[] Starts = new Vector2?[8];   // team order: west 0, 2, 4, 6; east 1, 3, 5, 7
        internal readonly List<Vector2> Iron = new();
        internal List<FloraInstance> Flora = new();
        [Serializable] private struct Obstacle { public float x, y, width, depth; }
        private Obstacle[] obstacles = Array.Empty<Obstacle>();
        internal int Seed;

        internal static string ProjectPath => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        internal static string MapsFolder => Path.Combine(Application.dataPath, "Resources", "PathTest");
        internal string Folder => Path.Combine(MapsFolder, Key);

        internal static bool ValidKey(string key) => key != null && Regex.IsMatch(key, "^[a-z][a-z0-9]{1,23}$");

        internal static MapDocument CreateNew(string key, string title, int width, int depth, float baseHeight = 6f)
        {
            var map = new MapDocument
            {
                Key = key, Title = title, Width = width, Depth = depth, Seed = Environment.TickCount & 0x7fffffff,
                SplatPerMeter = width * depth > 768 * 768 ? 2 : 4,
            };
            map.Heights = new float[map.Columns * map.Rows];
            for (int i = 0; i < map.Heights.Length; i++) map.Heights[i] = baseHeight;
            map.Splat1 = new Color32[map.SplatWidth * map.SplatHeight];
            map.Splat2 = new Color32[map.Splat1.Length];
            for (int i = 0; i < map.Splat1.Length; i++) map.Splat1[i] = new Color32(255, 0, 0, 0);
            return map;
        }

        // Editor maps on disk (folders with Splat1.png next to Map.json).
        internal static List<string> EditorMaps()
        {
            var keys = new List<string>();
            if (!Directory.Exists(MapsFolder)) return keys;
            foreach (string folder in Directory.GetDirectories(MapsFolder))
                if (File.Exists(Path.Combine(folder, "Map.json")) && File.Exists(Path.Combine(folder, "Splat1.png")))
                    keys.Add(Path.GetFileName(folder));
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        [Serializable] private sealed class Header
        {
            public int width, depth, grid, seed, splatPerMeter;
            public string title;
            public float[] heights;
            public Obstacle[] blockers;
        }

        internal static MapDocument Load(string key)
        {
            var map = new MapDocument { Key = key };
            string text = File.ReadAllText(Path.Combine(map.Folder, "Map.json"));
            var header = JsonUtility.FromJson<Header>(text);
            if (header.grid != Grid) throw new InvalidDataException($"Map {key} uses a {header.grid} m grid, the editor needs {Grid} m.");
            map.Width = header.width;
            map.Depth = header.depth;
            map.Seed = header.seed;
            map.Title = string.IsNullOrEmpty(header.title) ? key : header.title;
            map.Heights = header.heights;
            map.obstacles = header.blockers ?? Array.Empty<Obstacle>();
            map.SplatPerMeter = header.splatPerMeter > 0 ? header.splatPerMeter : 4;
            if (map.Heights == null || map.Heights.Length != map.Columns * map.Rows)
                throw new InvalidDataException($"Map {key}: heights do not match {map.Width} x {map.Depth} m.");
            var starts = Pairs(text, "starts");
            for (int i = 0; i < Mathf.Min(map.Starts.Length, starts.Count); i++) map.Starts[i] = starts[i];
            map.Iron.AddRange(Pairs(text, "iron"));
            map.Splat1 = ReadSplat(Path.Combine(map.Folder, "Splat1.png"), map.SplatWidth, map.SplatHeight, true);
            map.Splat2 = ReadSplat(Path.Combine(map.Folder, "Splat2.png"), map.SplatWidth, map.SplatHeight, false);
            string flora = Path.Combine(map.Folder, "Instances.bytes");
            if (File.Exists(flora)) map.Flora = FloraInstance.Read(File.ReadAllBytes(flora), out _);
            return map;
        }

        private static Color32[] ReadSplat(string path, int width, int height, bool first)
        {
            if (!File.Exists(path))
            {
                var empty = new Color32[width * height];
                if (first) for (int i = 0; i < empty.Length; i++) empty[i] = new Color32(255, 0, 0, 0);
                return empty;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                texture.LoadImage(File.ReadAllBytes(path));
                if (texture.width != width || texture.height != height)
                    throw new InvalidDataException($"{Path.GetFileName(path)} is {texture.width} x {texture.height}, expected {width} x {height}.");
                return texture.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.Destroy(texture);
            }
        }

        // [[x, z], ...] arrays from Map.json (JsonUtility cannot read nested arrays).
        private static List<Vector2> Pairs(string json, string field)
        {
            var result = new List<Vector2>();
            var start = Regex.Match(json, "\"" + field + "\"\\s*:\\s*\\[");
            if (!start.Success) return result;
            int depth = 1, i = start.Index + start.Length;
            int end = i;
            for (; end < json.Length && depth > 0; end++)
            {
                if (json[end] == '[') depth++;
                else if (json[end] == ']') depth--;
            }
            foreach (Match pair in Regex.Matches(json.Substring(i, end - i), @"\[\s*(-?[\d.eE+-]+)\s*,\s*(-?[\d.eE+-]+)"))
                result.Add(new Vector2(float.Parse(pair.Groups[1].Value, CultureInfo.InvariantCulture),
                    float.Parse(pair.Groups[2].Value, CultureInfo.InvariantCulture)));
            return result;
        }

        internal float HeightAt(float x, float z)
        {
            float column = Mathf.Clamp((x + Width * .5f) / Grid, 0f, Columns - 1f);
            float row = Mathf.Clamp((z + Depth * .5f) / Grid, 0f, Rows - 1f);
            int c = Mathf.Min((int)column, Columns - 2), r = Mathf.Min((int)row, Rows - 2);
            int a = r * Columns + c, b = a + Columns;
            float u = column - c, v = row - r;
            return u >= v
                ? (1f - u) * Heights[a] + (u - v) * Heights[a + 1] + v * Heights[b + 1]
                : (1f - v) * Heights[a] + (v - u) * Heights[b] + u * Heights[b + 1];
        }

        internal Vector3 NormalAt(float x, float z)
        {
            const float e = Grid;
            float dx = (HeightAt(x + e, z) - HeightAt(x - e, z)) / (2 * e);
            float dz = (HeightAt(x, z + e) - HeightAt(x, z - e)) / (2 * e);
            return new Vector3(-dx, 1f, -dz).normalized;
        }

        // Steepest slope (degrees) inside a radius, sampled on the 2 m grid.
        internal float MaxSlope(Vector2 centre, float radius)
        {
            float worst = 0f;
            for (float dz = -radius; dz <= radius; dz += Grid)
            for (float dx = -radius; dx <= radius; dx += Grid)
            {
                if (dx * dx + dz * dz > radius * radius) continue;
                float angle = Vector3.Angle(Vector3.up, NormalAt(centre.x + dx, centre.y + dz));
                if (angle > worst) worst = angle;
            }
            return worst;
        }

        internal float Weight(int layer, float x, float z)
        {
            int px = Mathf.Clamp((int)((x + Width * .5f) * SplatPerMeter), 0, SplatWidth - 1);
            int py = Mathf.Clamp((int)((z + Depth * .5f) * SplatPerMeter), 0, SplatHeight - 1);
            var c = (layer < 4 ? Splat1 : Splat2)[py * SplatWidth + px];
            int sum = c.r + c.g + c.b + c.a;
            var other = (layer < 4 ? Splat2 : Splat1)[py * SplatWidth + px];
            sum += other.r + other.g + other.b + other.a;
            byte value = (layer % 4) switch { 0 => c.r, 1 => c.g, 2 => c.b, _ => c.a };
            return sum == 0 ? 0f : value / (float)sum;
        }

        // Each consecutive pair adds one player per side.
        internal int StartCount => !Starts[2].HasValue || !Starts[3].HasValue ? 2
            : !Starts[4].HasValue || !Starts[5].HasValue ? 4
            : Starts[6].HasValue && Starts[7].HasValue ? 8 : 6;

        // ---------------------------------------------------------------- saving

        internal void Save()
        {
            Directory.CreateDirectory(Folder);
            WriteMeta(Folder, null);
            File.WriteAllText(Path.Combine(Folder, "Map.json"), Json(), new UTF8Encoding(false));
            WriteMeta(Path.Combine(Folder, "Map.json"), "PathTest/puncak/Map.json.meta");
            WriteSplat("Splat1.png", Splat1);
            WriteSplat("Splat2.png", Splat2);
            File.WriteAllBytes(Path.Combine(Folder, "Instances.bytes"), FloraInstance.Write(Flora));
            WriteMeta(Path.Combine(Folder, "Instances.bytes"), "PathTest/puncak/Flora.bytes.meta");
            var ground = Composite(Mathf.Min(2048, Width * 2), false);
            File.WriteAllBytes(Path.Combine(Folder, "Ground.jpg"), ground.EncodeToJPG(90));
            UnityEngine.Object.Destroy(ground);
            WriteMeta(Path.Combine(Folder, "Ground.jpg"), "PathTest/puncak/Ground.jpg.meta");
            string previewPath = Path.Combine(Application.dataPath, "Resources", "RtsUi", "Maps", Key + ".jpg");
            // Preserve authored previews with streets, landmarks and water when moving deposits or spawns.
            if (!File.Exists(Path.Combine(Folder, "District.json")) || !File.Exists(previewPath))
            {
                var preview = Composite(768, true);
                File.WriteAllBytes(previewPath, preview.EncodeToJPG(88));
                UnityEngine.Object.Destroy(preview);
            }
            WriteMeta(previewPath, "RtsUi/Maps/pasir.jpg.meta");
            UpdateCatalog();
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#endif
        }

        private void WriteSplat(string name, Color32[] pixels)
        {
            var texture = new Texture2D(SplatWidth, SplatHeight, TextureFormat.RGBA32, false, true);
            texture.SetPixels32(pixels);
            string path = Path.Combine(Folder, name);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.Destroy(texture);
            WriteMeta(path, "PathTest/wadi/SurfaceMask.png.meta", Mathf.Max(SplatWidth, SplatHeight));
        }

        // A .meta from a template next to a new file, so Unity imports it right (linear splats etc.).
        private static void WriteMeta(string path, string template, int maxSize = 0)
        {
            string meta = path + ".meta";
            if (File.Exists(meta)) return;
            string text = template == null
                ? "fileFormatVersion: 2\nguid: 0\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
                : File.ReadAllText(Path.Combine(Application.dataPath, "Resources", template));
            text = Regex.Replace(text, @"(?m)^guid: \w+", "guid: " + Guid.NewGuid().ToString("N"));
            if (maxSize > 0) text = Regex.Replace(text, @"maxTextureSize: \d+", "maxTextureSize: " + Mathf.Min(8192, Mathf.NextPowerOfTwo(maxSize)));
            File.WriteAllText(meta, text, new UTF8Encoding(false));
        }

        private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // Blocking radius per Recoil tree (Map.json "trees"), from the kit.
        internal IEnumerable<(float X, float Z, float Radius)> Blockers()
        {
            var kit = MapKit.FloraTypes;
            foreach (var item in Flora)
            {
                var type = kit[item.Type];
                float block = type.block;
                if (block <= 0f) continue;
                // Rocks: block = footprint radius at scale 1, so it grows with the rock (same rule in
                // Tools/update_blockers.py). Trees: saplings block less, as in export_puncak_flora.py.
                if (type.kind == "rock") yield return (item.X, item.Z, block * Mathf.Max(item.Scale, item.ScaleZ));
                else yield return (item.X, item.Z, item.Scale >= .6f ? block : block * .73f);
            }
        }

        private string Json()
        {
            var json = new StringBuilder(Heights.Length * 8 + 65536);
            json.Append("{\"width\":").Append(Width).Append(",\"depth\":").Append(Depth).Append(",\"grid\":").Append(Grid);
            json.Append(",\"seed\":").Append(Seed).Append(",\"hasGate\":false,\"scannedSurface\":true,\"editor\":true");
            json.Append(",\"splatPerMeter\":").Append(SplatPerMeter);
            json.Append(",\"title\":\"").Append(Title.Replace("\\", "").Replace("\"", "")).Append('"');
            json.Append(",\"starts\":[");
            int count = StartCount;
            for (int i = 0; i < count; i++)
            {
                var s = Starts[i] ?? Vector2.zero;
                json.Append(i > 0 ? "," : "").Append('[').Append(F(s.x)).Append(',').Append(F(s.y)).Append(']');
            }
            // Engineer spawn offsets in elmos, toward the middle of the map (as on Puncak Hijau).
            json.Append("],\"awal\":[");
            for (int i = 0; i < count; i++)
            {
                var s = Starts[i] ?? Vector2.zero;
                bool west = s.x < 0;
                json.Append(i > 0 ? "," : "").Append("{\"hadap\":").Append(west ? 1 : 3)
                    .Append(",\"insinyur\":[").Append(west ? 144 : -144).Append(',').Append(s.y < 0 ? 72 : -72).Append("]}");
            }
            json.Append("],\"iron\":[");
            for (int i = 0; i < Iron.Count; i++)
                json.Append(i > 0 ? "," : "").Append('[').Append(F(Iron[i].x)).Append(',').Append(F(Iron[i].y)).Append(']');
            json.Append("],\"blockers\":[");
            for (int i = 0; i < obstacles.Length; i++)
                json.Append(i > 0 ? "," : "").Append(JsonUtility.ToJson(obstacles[i]));
            json.Append("],\"trees\":[");
            bool first = true;
            foreach (var (x, z, r) in Blockers())
            {
                json.Append(first ? "" : ",").Append('[').Append(F(x)).Append(',').Append(F(z)).Append(',').Append(F(r)).Append(']');
                first = false;
            }
            json.Append("],\"heights\":[");
            for (int i = 0; i < Heights.Length; i++)
                json.Append(i > 0 ? "," : "").Append(Heights[i].ToString("0.####", CultureInfo.InvariantCulture));
            json.Append("]}");
            return json.ToString();
        }

        // Layer colours mixed by the splats; with relief shading for the menu preview.
        internal Texture2D Composite(int size, bool shaded)
        {
            int w = size, h = Mathf.Max(1, Mathf.RoundToInt(size * Depth / (float)Width));
            var colors = new Color[MapKit.LayerCount];
            for (int i = 0; i < colors.Length; i++) colors[i] = MapKit.LayerColor(i);
            var pixels = new Color32[w * h];
            var light = new Vector3(-.45f, .75f, .5f).normalized;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float wx = (x + .5f) / w * Width - Width * .5f, wz = (y + .5f) / h * Depth - Depth * .5f;
                int px = Mathf.Clamp((int)((x + .5f) / w * SplatWidth), 0, SplatWidth - 1);
                int py = Mathf.Clamp((int)((y + .5f) / h * SplatHeight), 0, SplatHeight - 1);
                Color32 a = Splat1[py * SplatWidth + px], b = Splat2[py * SplatWidth + px];
                float sum = a.r + a.g + a.b + a.a + b.r + b.g + b.b + b.a;
                Color c = sum <= 0 ? colors[0]
                    : (colors[0] * a.r + colors[1] * a.g + colors[2] * a.b + colors[3] * a.a
                       + colors[4] * b.r + colors[5] * b.g + colors[6] * b.b + colors[7] * b.a) / sum;
                if (shaded)
                {
                    var n = NormalAt(wx, wz);
                    if (n.y < .88f) c = Color.Lerp(c, colors[MapKit.CliffLayer], Mathf.InverseLerp(.93f, .85f, n.y));
                    c *= Mathf.Lerp(.55f, 1.25f, Mathf.Clamp01(Vector3.Dot(n, light)));
                }
                // Texture row 0 is the south edge; EncodeToJPG flips it so the image top is north.
                pixels[y * w + x] = c.gamma;
            }
            if (shaded)
            {
                // Trees darken the preview so forests read on the map card.
                foreach (var item in Flora)
                {
                    if (MapKit.FloraTypes[item.Type].kind != "tree") continue;
                    int x = (int)((item.X / Width + .5f) * w), y = (int)((item.Z / Depth + .5f) * h);
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    var p = pixels[y * w + x];
                    pixels[y * w + x] = new Color32((byte)(p.r * .55f), (byte)(p.g * .62f), (byte)(p.b * .5f), 255);
                }
            }
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        [Serializable] private sealed class CatalogFile { public CatalogMap[] maps; }
        [Serializable] private sealed class CatalogMap
        {
            public string key, title;
            public float aspect;
            public int widthMeters, heightMeters;
            public Vector2[] starts, iron;
            public bool editor;
        }

        private void UpdateCatalog()
        {
            string path = Path.Combine(Application.dataPath, "Resources", "RtsUi", "Maps.json");
            var catalog = JsonUtility.FromJson<CatalogFile>(File.ReadAllText(path));
            var maps = new List<CatalogMap>(catalog.maps);
            maps.RemoveAll(m => m.key == Key);
            // The menu lists slots team by team: west starts (even teams) first, then east (odd teams).
            var starts = new List<Vector2>();
            for (int i = 0; i < StartCount; i += 2) starts.Add(Card(Starts[i] ?? Vector2.zero));
            for (int i = 1; i < StartCount; i += 2) starts.Add(Card(Starts[i] ?? Vector2.zero));
            var iron = new List<Vector2>();
            foreach (var p in Iron) iron.Add(Card(p));
            maps.Add(new CatalogMap
            {
                key = Key, title = Title, aspect = Width / (float)Depth, widthMeters = Width, heightMeters = Depth,
                starts = starts.ToArray(), iron = iron.ToArray(), editor = true,
            });
            catalog.maps = maps.ToArray();
            File.WriteAllText(path, JsonUtility.ToJson(catalog, true) + "\n", new UTF8Encoding(false));
        }

        private Vector2 Card(Vector2 p) =>
            new((float)Math.Round((p.x + Width * .5f) / Width, 6), (float)Math.Round(.5f - p.y / Depth, 6));
    }
}
