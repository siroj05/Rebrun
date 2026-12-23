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
        internal static float TileMetres = 340f, Speed = 2.6f, Shade = .5f, Cover = .46f;
        private static readonly Vector2 WindDirection = new Vector2(.94f, .34f).normalized;

        private Light sun;
        private UniversalAdditionalLightData sunData;
        private Texture2D pattern;
        private Texture oldCookie;
        private Vector2 oldSize, oldOffset, offset;
        private float tileMetres;

        internal static CloudShadows Attach(GameObject host, bool wideSky = false)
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
            // Cover the entire diagonal of Sundering Pass (2 km square) in a single tile.
            clouds.tileMetres = wideSky ? 3000f : TileMetres;
            clouds.pattern = Pattern(1234, wideSky);
            sun.cookie = clouds.pattern;
            clouds.sunData.lightCookieSize = Vector2.one * clouds.tileMetres;
            return clouds;
        }

        private void LateUpdate()
        {
            if (sun == null) return;
            offset += WindDirection * (Speed * Time.deltaTime);
            offset.x %= tileMetres;
            offset.y %= tileMetres;
            sunData.lightCookieOffset = offset;
        }

        // Light let through per texel: 1 in clear sky, down to 1 - Shade under thick cloud, soft edges.
        private static Texture2D Pattern(int seed, bool wideSky)
        {
            int size = wideSky ? 512 : 256;
            float shade = wideSky ? .32f : Shade;
            float low = wideSky ? .38f : Cover, high = wideSky ? .71f : Cover + .2f;
            var lattice = new float[4][];
            var random = new System.Random(seed);
            int[] cells = wideSky ? new[] { 22, 47, 101, 205 } : new[] { 4, 8, 16, 32 };
            for (int o = 0; o < 4; o++)
            {
                lattice[o] = new float[cells[o] * cells[o]];
                for (int i = 0; i < lattice[o].Length; i++) lattice[o][i] = (float)random.NextDouble();
            }
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                if (wideSky)
                {
                    // Periodic distortion breaks up the lattice while preserving the wrap at every edge.
                    int n = cells[0];
                    float dx = Periodic(lattice[0], n, (u + .42f) * n, (v + .19f) * n);
                    float dy = Periodic(lattice[0], n, (u + .12f) * n, (v - .29f) * n);
                    u += .021f * (dx - .5f);
                    v += .021f * (dy - .5f);
                }
                float sum = 0, amplitude = .5f, total = 0;
                for (int o = 0; o < 4; o++)
                {
                    sum += amplitude * Periodic(lattice[o], cells[o], u * cells[o], v * cells[o]);
                    total += amplitude;
                    amplitude *= wideSky ? .55f : .5f;
                }
                float cloud = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(low, high, sum / total));
                byte light = (byte)Mathf.RoundToInt((1f - shade * cloud) * 255f);
                pixels[y * size + x] = new Color32(light, light, light, light);
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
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
