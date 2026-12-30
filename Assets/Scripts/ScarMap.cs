using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Permanent explosion scars on the ground. Shells that land on the terrain stamp a procedural scorch and
    /// crater (RTS/Scar Stamp) into one map-wide render texture, about 4 texels per metre. Every terrain shader
    /// reads it as a global (_ScarMap, ApplyScars in TerrainPBR): darker soot, churned soil and a crater bent into
    /// the normal. Nothing fades: the battlefield keeps every hit until the match ends, like the ground scars of
    /// BAR / Spring and the scorch decals of SupCom, but without a decal limit.
    /// </summary>
    internal sealed class ScarMap : MonoBehaviour
    {
        private const float TexelsPerMetre = 4f, MaxDepth = 1.1f;
        private const int MaxSize = 4096;
        private static readonly int MapId = Shader.PropertyToID("_ScarMap");
        private static readonly int RectId = Shader.PropertyToID("_ScarRect");
        private static readonly int StepId = Shader.PropertyToID("_ScarStep");
        private static readonly int OnId = Shader.PropertyToID("_ScarOn");
        private static readonly int StampId = Shader.PropertyToID("_Stamp");
        private static readonly int ShapeId = Shader.PropertyToID("_Shape");

        private struct Pending
        {
            internal Vector3 Point;
            internal float Radius, Depth, Soot, Bowl;
            internal int Seed;
        }

        private GalanganPathTest terrain;
        private RenderTexture map;
        private Material stamp;
        private Mesh quad;
        private CommandBuffer commands;
        private readonly List<Pending> pending = new();
        private float westX, southZ, width, depth;

        internal int Count { get; private set; }
        internal Vector3 TestSootCentre;
        internal Vector4 TestRect => Shader.GetGlobalVector(RectId);

        internal static ScarMap Attach(GalanganPathTest terrain)
        {
            var scars = terrain.gameObject.AddComponent<ScarMap>();
            scars.terrain = terrain;
            var shader = Resources.Load<Shader>("Faction2/ScarStamp");
            if (shader == null || !shader.isSupported) return scars;
            (scars.width, scars.depth) = (terrain.HalfWidth * 2f, terrain.HalfDepth * 2f);
            (scars.westX, scars.southZ) = (-terrain.HalfWidth, -terrain.HalfDepth);
            int columns = Mathf.Clamp(Mathf.CeilToInt(scars.width * TexelsPerMetre), 64, MaxSize);
            int rows = Mathf.Clamp(Mathf.CeilToInt(scars.depth * TexelsPerMetre), 64, MaxSize);
            scars.map = new RenderTexture(columns, rows, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "Scar map", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, useMipMap = false
            };
            scars.map.Create();
            var clear = RenderTexture.active;
            RenderTexture.active = scars.map;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = clear;
            scars.stamp = new Material(shader) { name = "Scar stamp" };
            scars.quad = new Mesh { name = "Scar quad" };
            scars.quad.SetVertices(new[] { new Vector3(-1, -1), new Vector3(1, -1), new Vector3(1, 1), new Vector3(-1, 1) });
            scars.quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            scars.quad.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            scars.commands = new CommandBuffer { name = "Scar stamps" };
            Shader.SetGlobalTexture(MapId, scars.map);
            Shader.SetGlobalVector(RectId, new Vector4(scars.westX, scars.southZ, 1f / scars.width, 1f / scars.depth));
            Shader.SetGlobalVector(StepId, new Vector4(1f / columns, 1f / rows, scars.width / columns, scars.depth / rows));
            Shader.SetGlobalFloat(OnId, 1f);
            return scars;
        }

        // A shell landing on the ground. kind: "tier1".."tier5" the crater of that explosion size (SmokeCards),
        // "artileri" big crater, "small" bullet pit, "scout" and "bangunan" the scorch of a vehicle and of a building (no
        // crater), anything else a normal shell; scale = the effect scale Recoil sends
        // (about 1). Air bursts well above the ground leave nothing.
        internal void Hit(Vector3 point, string kind, float scale, int seed)
        {
            if (map == null) return;
            float ground = terrain.SurfaceHeight(point);
            if (point.y - ground > 2.5f) return;
            scale = Mathf.Clamp(scale <= 0f ? 1f : scale, .4f, 3f);
            var r = new System.Random(seed);
            float jitter = .85f + .3f * (float)r.NextDouble();
            Pending scar = kind switch
            {
                "tier1" => new Pending { Radius = 1f, Depth = .1f, Soot = .8f, Bowl = .3f },
                "tier2" => new Pending { Radius = 1.6f, Depth = .22f, Soot = .9f, Bowl = .32f },
                "tier3" => new Pending { Radius = 2.2f, Depth = .34f, Soot = .95f, Bowl = .33f },
                "tier4" => new Pending { Radius = 3.2f, Depth = .56f, Soot = 1f, Bowl = .36f },
                "tier5" => new Pending { Radius = 4.7f, Depth = .85f, Soot = 1f, Bowl = .38f },
                "artileri" => new Pending { Radius = 3.4f, Depth = .62f, Soot = 1f, Bowl = .36f },
                "small" => new Pending { Radius = .75f, Depth = .06f, Soot = .7f, Bowl = .3f },
                "scout" => new Pending { Radius = 3.1f * scale, Depth = 0f, Soot = 1f, Bowl = .42f },
                "prajurit" => new Pending { Radius = 1.25f, Depth = 0f, Soot = .9f, Bowl = .42f },   // an exploded trooper
                "bangunan" => new Pending { Radius = 8.2f * scale, Depth = 0f, Soot = .95f, Bowl = .45f },
                "roket" => new Pending { Radius = 2.2f * scale, Depth = .3f, Soot = 1f, Bowl = .3f },
                _ => new Pending { Radius = 1.7f * scale, Depth = .26f * Mathf.Min(scale, 1.6f), Soot = .9f, Bowl = .32f },
            };
            scar.Radius *= jitter;
            scar.Point = point;
            scar.Seed = seed;
            pending.Add(scar);
        }

        // The district's old shell holes share the same lighting, normals and draw pass as fresh impacts.
        internal void OldCrater(Vector3 point, float radius, int seed)
        {
            if (map == null) return;
            // The torn-up ground of a heavy bomb is wide, its hole is not.
            float hole = Mathf.Min(radius, 2.6f + (radius - 2.6f) * .35f);
            pending.Add(new Pending { Point = point, Radius = radius * 1.95f, Depth = Mathf.Min(MaxDepth, hole * .25f),
                Soot = .79f, Bowl = .47f * hole / radius, Seed = seed });
        }

        private void LateUpdate()
        {
            if (pending.Count == 0 || map == null) return;
            commands.Clear();
            commands.SetRenderTarget(map);
            commands.SetViewProjectionMatrices(Matrix4x4.identity,
                GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(0, 1, 0, 1, -1, 1), false));
            foreach (var scar in pending)
            {
                var r = new System.Random(scar.Seed);
                float u = (scar.Point.x - westX) / width, v = (scar.Point.z - southZ) / depth;
                // Radius in metres -> uv per axis (the map is not square); the turn happens in metres first.
                var place = Matrix4x4.TRS(new Vector3(u, v, 0), Quaternion.identity, new Vector3(1f / width, 1f / depth, 1f))
                    * Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 0, (float)r.NextDouble() * 360f), Vector3.one * scar.Radius);
                var block = new MaterialPropertyBlock();
                block.SetVector(StampId, new Vector4((float)r.NextDouble() * 97f, (float)r.NextDouble() * 97f,
                    Mathf.Clamp01(scar.Depth / MaxDepth), scar.Soot));
                block.SetVector(ShapeId, new Vector4(scar.Bowl, 0, 0, 0));
                commands.DrawMesh(quad, place, stamp, 0, 0, block);
                Count++;
            }
            pending.Clear();
            Graphics.ExecuteCommandBuffer(commands);
        }

        // Test: brightest value per channel in the scar texture (proves stamps reached it).
        internal Color TestPeak()
        {
            if (map == null) return Color.clear;
            var active = RenderTexture.active;
            RenderTexture.active = map;
            var read = new Texture2D(map.width, map.height, TextureFormat.RGBA32, false, true);
            read.ReadPixels(new Rect(0, 0, map.width, map.height), 0, 0);
            RenderTexture.active = active;
            var peak = Color.clear;
            var pixels = read.GetPixels32();
            double sx = 0, sz = 0;
            int n = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                peak = new Color(Mathf.Max(peak.r, c.r / 255f), Mathf.Max(peak.g, c.g / 255f), Mathf.Max(peak.b, c.b / 255f), Mathf.Max(peak.a, c.a / 255f));
                if (c.r > 128) { sx += i % map.width; sz += i / map.width; n++; }
            }
            Destroy(read);
            if (n > 0)
                TestSootCentre = new Vector3(westX + (float)(sx / n + .5) / map.width * width, n, southZ + (float)(sz / n + .5) / map.height * depth);
            return peak;
        }

        private void OnDestroy()
        {
            Shader.SetGlobalFloat(OnId, 0f);
            commands?.Release();
            if (map != null) { map.Release(); Destroy(map); }
            if (stamp != null) Destroy(stamp);
            if (quad != null) Destroy(quad);
        }
    }
}
