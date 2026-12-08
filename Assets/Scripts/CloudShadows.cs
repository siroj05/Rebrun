using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Rts.Ui
{
    /// <summary>
    /// Cloud shadows drifting across the map: a soft, tileable cloud pattern set as the sun's light cookie (URP),
    /// scrolled with the wind. Shades terrain, units and buildings alike (every lit shader has _LIGHT_COOKIES).
    /// The pattern is generated here from periodic value noise; no texture asset.
    /// </summary>
    internal sealed class CloudShadows : MonoBehaviour
    {
        private const int Size = 256;
        internal static float TileMetres = 340f, Speed = 2.6f, Shade = .5f, Cover = .46f;
        private static readonly Vector2 WindDirection = new Vector2(.94f, .34f).normalized;

        private Light sun;
        private UniversalAdditionalLightData sunData;
        private Texture2D pattern;
        private Texture oldCookie;
        private Vector2 oldSize, oldOffset, offset;

        internal static CloudShadows Attach(GameObject host)
        {
            var sun = RenderSettings.sun;
            if (sun == null)
                foreach (var light in FindObjectsByType<Light>())
                    if (light.type == LightType.Directional) { sun = light; break; }
            if (sun == null) return null;
            var clouds = host.AddComponent<CloudShadows>();
            clouds.sun = sun;
            clouds.sunData = sun.GetUniversalAdditionalLightData();
            clouds.oldCookie = sun.cookie;
            (clouds.oldSize, clouds.oldOffset) = (clouds.sunData.lightCookieSize, clouds.sunData.lightCookieOffset);
            clouds.pattern = Pattern(1234);
            sun.cookie = clouds.pattern;
            clouds.sunData.lightCookieSize = new Vector2(TileMetres, TileMetres);
            return clouds;
        }

        private void LateUpdate()
        {
            if (sun == null) return;
            offset += WindDirection * (Speed * Time.deltaTime);
            offset.x %= TileMetres;
            offset.y %= TileMetres;
            sunData.lightCookieOffset = offset;
        }

        // Light let through per texel: 1 in clear sky, down to 1 - Shade under thick cloud, soft edges.
        private static Texture2D Pattern(int seed)
        {
            var lattice = new float[4][];
            var random = new System.Random(seed);
            int[] cells = { 4, 8, 16, 32 };
            for (int o = 0; o < 4; o++)
            {
                lattice[o] = new float[cells[o] * cells[o]];
                for (int i = 0; i < lattice[o].Length; i++) lattice[o][i] = (float)random.NextDouble();
            }
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float sum = 0, amplitude = .5f, total = 0;
                for (int o = 0; o < 4; o++)
                {
                    sum += amplitude * Periodic(lattice[o], cells[o], (float)x / Size * cells[o], (float)y / Size * cells[o]);
                    total += amplitude;
                    amplitude *= .5f;
                }
                float cloud = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Cover, Cover + .2f, sum / total));
                byte light = (byte)Mathf.RoundToInt((1f - Shade * cloud) * 255f);
                pixels[y * Size + x] = new Color32(light, light, light, light);
            }
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true)
            {
                name = "Cloud shadows", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static float Periodic(float[] lattice, int cells, float x, float y)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            float At(int i, int j) => lattice[((j % cells + cells) % cells) * cells + (i % cells + cells) % cells];
            return Mathf.Lerp(Mathf.Lerp(At(x0, y0), At(x0 + 1, y0), fx), Mathf.Lerp(At(x0, y0 + 1), At(x0 + 1, y0 + 1), fx), fy);
        }

        private void OnDestroy()
        {
            if (sun != null)
            {
                sun.cookie = oldCookie;
                sunData.lightCookieSize = oldSize;
                sunData.lightCookieOffset = oldOffset;
            }
            if (pattern != null) Destroy(pattern);
        }
    }
}
