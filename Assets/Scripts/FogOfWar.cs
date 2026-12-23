using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Fog of war of the Faction II match. Recoil sends its own LOS and radar grid ("FOG" lines, terrain-aware);
    /// this turns it into a small brightness texture that every terrain shader multiplies in (TerrainPBR).
    /// Look follows the v3 / BAR LOS view: normal in sight, a little darker under radar, dark when unseen.
    /// Cells fade over a third of a second so the edge moves smoothly with the units.
    /// </summary>
    internal sealed class FogOfWar
    {
        internal const float Unseen = .5f, Radar = .7f, InSight = 1f;
        private static readonly int TextureId = Shader.PropertyToID("_FogOfWar");
        private static readonly int RectId = Shader.PropertyToID("_FogOfWarRect");
        private static readonly int OnId = Shader.PropertyToID("_FogOfWarOn");

        private readonly float westX, southZ;
        private Texture2D texture;
        private float[] target, current;
        private byte[] pixels;
        private int columns, rows;
        private bool settled = true;
        private float cellSize = 1f;

        internal FogOfWar(float westX, float southZ)
        {
            (this.westX, this.southZ) = (westX, southZ);
        }

        // FOG|columns|rows|cell elmos|digits; digit row 0 is the north edge (Recoil z = 0, Unity south).
        internal void Receive(string[] p)
        {
            int c = int.Parse(p[1]), r = int.Parse(p[2]);
            float cell = float.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture) / 8f;
            cellSize = cell;
            string data = p[4];
            if (data.Length < c * r) return;
            if (texture == null || c != columns || r != rows)
            {
                if (texture != null) Object.Destroy(texture);
                (columns, rows) = (c, r);
                texture = new Texture2D(c, r, TextureFormat.R8, false, true)
                {
                    name = "Fog of war", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
                };
                target = new float[c * r];
                current = new float[c * r];
                pixels = new byte[c * r];
                for (int i = 0; i < current.Length; i++) current[i] = -1f;
                Shader.SetGlobalTexture(TextureId, texture);
                Shader.SetGlobalVector(RectId, new Vector4(westX, southZ, 1f / (c * cell), 1f / (r * cell)));
            }
            // Recoil z grows with Unity z (both measured from the same edge), so digit rows map to texture rows.
            for (int i = 0; i < target.Length; i++)
                target[i] = data[i] == '2' ? InSight : data[i] == '1' ? Radar : Unseen;
            settled = false;
            Shader.SetGlobalFloat(OnId, 1f);
        }

        // True where our units see the ground right now (also before the first grid arrives).
        internal bool InSightAt(Vector3 point)
        {
            if (target == null) return true;
            int c = Mathf.Clamp((int)((point.x - westX) / cellSize), 0, columns - 1);
            int r = Mathf.Clamp((int)((point.z - southZ) / cellSize), 0, rows - 1);
            return target[r * columns + c] >= InSight;
        }

        internal void Update(float deltaTime)
        {
            if (texture == null || settled) return;
            float step = deltaTime * 3f;
            settled = true;
            for (int i = 0; i < current.Length; i++)
            {
                float value = current[i] < 0f ? target[i] : Mathf.MoveTowards(current[i], target[i], step);
                current[i] = value;
                if (value != target[i]) settled = false;
                pixels[i] = (byte)Mathf.RoundToInt(value * 255f);
            }
            texture.SetPixelData(pixels, 0);
            texture.Apply(false);
        }

        internal void Dispose()
        {
            Shader.SetGlobalFloat(OnId, 0f);
            if (texture != null) Object.Destroy(texture);
            texture = null;
        }
    }
}
