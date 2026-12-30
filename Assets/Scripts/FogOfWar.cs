using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Fog of war of the Faction II match. Recoil sends its own LOS and radar grid ("FOG" lines: hills, houses and woods hide what is
    /// behind them); this turns it into a small brightness texture that every terrain shader multiplies in (TerrainPBR).
    /// Normal in sight, darker and greyer under radar, dark when unseen: the edge has to be read at a glance now that houses throw
    /// shadows on the view (the shaders take the colour out, BfUnseen in Battlefield.hlsl).
    /// Cells fade over a third of a second so the edge moves smoothly with the units.
    /// </summary>
    internal sealed class FogOfWar
    {
        internal const float Unseen = .53f, Radar = .65f, InSight = 1f;
        private static readonly int TextureId = Shader.PropertyToID("_FogOfWar");
        private static readonly int RectId = Shader.PropertyToID("_FogOfWarRect");
        private static readonly int OnId = Shader.PropertyToID("_FogOfWarOn");

        private readonly float westX, southZ;
        private Texture2D texture;
        private float[] target, current;
        private byte[] pixels, state;       // state: quarters of the cell in sight, + 5 under radar
        private int[] fading;               // the cells that have not reached their brightness yet: hundreds, of a hundred thousand
        private bool[] listed;
        private int columns, rows, fadingCount;
        private bool fresh;
        private float cellSize = 1f;
        private readonly float[] brightness = new float[9];
        private readonly IReadOnlyList<Battlefield.House> houses;
        private (int[] Inside, int[] Around)[] covers = System.Array.Empty<(int[], int[])>();

        internal FogOfWar(float westX, float southZ, IReadOnlyList<Battlefield.House> houses = null)
        {
            (this.westX, this.southZ, this.houses) = (westX, southZ, houses);
            for (int s = 0; s < 9; s++) brightness[s] = s < 5 ? Mathf.Lerp(Unseen, InSight, s / 4f) : Mathf.Lerp(Radar, InSight, (s - 5) / 4f);
        }

        // FOG|columns|rows|cell elmos|cells; row 0 is the north edge (Recoil z = 0, Unity south). One digit per cell (2 in sight, 1 radar,
        // 0 unseen), or from the forked engine with a sixth field runs of a letter and how often it comes: a to e = none to all four
        // quarters of the cell in sight, f to i = none to three quarters and the rest on radar.
        internal void Receive(string[] p)
        {
            int c = int.Parse(p[1]), r = int.Parse(p[2]);
            string data = p[4];
            bool runs = p.Length > 5;
            if (!runs && data.Length < c * r) return;
            if (texture == null || c != columns || r != rows)
            {
                float cell = float.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture) / 8f;
                Lay(c, r, cell);
            }
            // Recoil z grows with Unity z (both measured from the same edge), so rows map to texture rows.
            if (runs)
            {
                int at = 0;
                for (int i = 0; i < data.Length && at < state.Length;)
                {
                    byte value = (byte)Mathf.Clamp(data[i++] - 'a', 0, 8);
                    int count = 0;
                    while (i < data.Length && data[i] <= '9') count = count * 10 + data[i++] - '0';
                    for (int end = Mathf.Min(state.Length, at + Mathf.Max(1, count)); at < end; at++) state[at] = value;
                }
            }
            else for (int i = 0; i < state.Length; i++) state[i] = (byte)(data[i] == '2' ? 4 : data[i] == '1' ? 5 : 0);

            for (int i = 0; i < state.Length; i++) if (brightness[state[i]] != target[i]) Fade(i, brightness[state[i]]);
            // Who sees one side of a house sees a house: without this its own shadow would lie across its roof.
            foreach (var (inside, around) in covers)
            {
                float best = Unseen;
                foreach (int i in around) best = Mathf.Max(best, brightness[state[i]]);
                foreach (int i in inside) Fade(i, best);
            }
            Shader.SetGlobalFloat(OnId, 1f);
        }

        private void Fade(int i, float value)
        {
            target[i] = value;
            if (fresh || listed[i]) return;
            listed[i] = true;
            fading[fadingCount++] = i;
        }

        private void Lay(int c, int r, float cell)
        {
            if (texture != null) Object.Destroy(texture);
            (columns, rows, cellSize) = (c, r, cell);
            texture = new Texture2D(c, r, TextureFormat.R8, false, true)
            {
                name = "Fog of war", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            target = new float[c * r];
            current = new float[c * r];
            pixels = new byte[c * r];
            state = new byte[c * r];
            fading = new int[c * r];
            listed = new bool[c * r];
            (fadingCount, fresh) = (0, true);
            Shader.SetGlobalTexture(TextureId, texture);
            Shader.SetGlobalVector(RectId, new Vector4(westX, southZ, 1f / (c * cell), 1f / (r * cell)));
            // Coarse grids (the official engine: 16 m) do not know houses.
            if (houses == null || cell > 6f) return;
            covers = new (int[], int[])[houses.Count];
            for (int h = 0; h < covers.Length; h++) covers[h] = (Cells(houses[h], 1.5f), Cells(houses[h], cell + 1.5f));
        }

        // Cells whose middle lies on the house or at most `margin` beside it.
        private int[] Cells(Battlefield.House house, float margin)
        {
            var list = new List<int>();
            float reach = house.Half.magnitude + margin, cos = Mathf.Cos(house.Yaw), sin = Mathf.Sin(house.Yaw);
            int c0 = Mathf.Max(0, (int)((house.At.x - reach - westX) / cellSize)), c1 = Mathf.Min(columns - 1, (int)((house.At.x + reach - westX) / cellSize));
            int r0 = Mathf.Max(0, (int)((house.At.y - reach - southZ) / cellSize)), r1 = Mathf.Min(rows - 1, (int)((house.At.y + reach - southZ) / cellSize));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    float x = westX + (c + .5f) * cellSize - house.At.x, z = southZ + (r + .5f) * cellSize - house.At.y;
                    if (Mathf.Abs(x * cos - z * sin) <= house.Half.x + margin && Mathf.Abs(x * sin + z * cos) <= house.Half.y + margin) list.Add(r * columns + c);
                }
            return list.ToArray();
        }

        // True where our units see the ground right now (also before the first grid arrives).
        internal bool InSightAt(Vector3 point)
        {
            if (state == null) return true;
            int c = Mathf.Clamp((int)((point.x - westX) / cellSize), 0, columns - 1);
            int r = Mathf.Clamp((int)((point.z - southZ) / cellSize), 0, rows - 1);
            int seen = state[r * columns + c];
            return (seen < 5 ? seen : seen - 5) >= 2;
        }

        internal void Update(float deltaTime)
        {
            if (texture == null || !fresh && fadingCount == 0) return;
            if (fresh)      // the first picture is there at once
            {
                fresh = false;
                for (int i = 0; i < target.Length; i++) pixels[i] = (byte)Mathf.RoundToInt((current[i] = target[i]) * 255f);
            }
            float step = deltaTime * 3f;
            int left = 0;
            for (int k = 0; k < fadingCount; k++)
            {
                int i = fading[k];
                float value = current[i] = Mathf.MoveTowards(current[i], target[i], step);
                pixels[i] = (byte)Mathf.RoundToInt(value * 255f);
                if (value != target[i]) fading[left++] = i; else listed[i] = false;
            }
            fadingCount = left;
            texture.SetPixelData(pixels, 0);
            texture.Apply(false);
        }

        internal string TestSummary() => $"{columns} x {rows} cells of {cellSize:0.#} m, {covers.Length} houses, {fadingCount} fading";

        internal void Dispose()
        {
            Shader.SetGlobalFloat(OnId, 0f);
            if (texture != null) Object.Destroy(texture);
            texture = null;
        }
    }
}
