using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Everything long and thin in the air: tracers, glowing shells, rocket flames and the faint smoke a shell leaves behind.
    /// Filled again every frame and drawn as camera-facing strips in two instanced draws, the smoke under the smoke cards and the
    /// glow on top of them.
    /// </summary>
    internal sealed class Beams : IDisposable
    {
        private const int Capacity = 2048, Stride = 64;

        [StructLayout(LayoutKind.Sequential)] private struct Beam { internal Vector4 Head, Tail, Core, Glow; }

        private sealed class Batch
        {
            private readonly Beam[] beams = new Beam[Capacity];
            private readonly GraphicsBuffer buffer = new(GraphicsBuffer.Target.Structured, Capacity, Stride);
            private readonly Material material;
            internal int Count;

            internal Batch(Shader shader, string name, int queue)
            {
                material = new Material(shader) { name = name, renderQueue = queue };
                material.SetBuffer("_Beams", buffer);
            }

            internal void Add(in Beam beam) { if (Count < Capacity) beams[Count++] = beam; }

            internal void Draw(Camera camera)
            {
                if (Count == 0) return;
                buffer.SetData(beams, 0, 0, Count);
                material.SetFloat("_Haze", RenderSettings.fog ? 1f : 0f);
                var bounds = new Bounds(camera.transform.position, Vector3.one * 4000f);
                Graphics.RenderPrimitives(new RenderParams(material) { worldBounds = bounds, camera = camera },
                    MeshTopology.Triangles, 6, Count);
                Count = 0;
            }

            internal void Dispose()
            {
                buffer.Release();
                UnityEngine.Object.Destroy(material);
            }
        }

        private readonly Batch smoke, light;

        internal Beams()
        {
            var shader = Resources.Load<Shader>("CombatFx/Beams");
            smoke = new Batch(shader, "Shell smoke", 2988);     // right before the smoke cards (2990)
            light = new Batch(shader, "Tracers", 3000);
        }

        /// <summary>A streak that is brightest behind its head. half: half width in metres.</summary>
        internal void Streak(Vector3 head, Vector3 tail, float half, float power, Vector4 core, Vector4 glow) =>
            Glow(head, tail, half, power, core, glow, 0f);

        internal void Ball(Vector3 centre, float half, float power, Vector4 core, Vector4 glow) =>
            Glow(centre, centre, half, power, core, glow, 1f);

        /// <summary>A straight line, as bright at one end as at the other. fades: its last fifth thins out (a shot into the open).</summary>
        internal void Line(Vector3 from, Vector3 to, float half, float power, Vector4 core, Vector4 glow, bool fades) =>
            Glow(to, from, half, power, core, glow, fades ? 4f : 3f);

        private void Glow(Vector3 head, Vector3 tail, float half, float power, Vector4 core, Vector4 glow, float kind)
        {
            glow.w = kind;
            core.w = power;
            light.Add(new Beam { Head = Four(head, half), Tail = Four(tail, half), Core = core, Glow = glow });
        }

        /// <summary>Smoke from a to b. The ages run from 0 (fresh) to 1 (gone); outside that range nothing shows.</summary>
        internal void Smoke(Vector3 a, Vector3 b, float ageA, float ageB, float size, float opacity, Vector4 colour, float seed)
        {
            if (Mathf.Max(ageA, ageB) <= 0f || Mathf.Min(ageA, ageB) >= 1f) return;
            float Half(float age) => (.09f + .22f * Mathf.Clamp01(age)) * size;
            colour.w = opacity;
            smoke.Add(new Beam { Head = Four(b, Half(ageB)), Tail = Four(a, Half(ageA)), Core = colour, Glow = new Vector4(ageB, ageA, seed, 2f) });
        }

        /// <summary>One piece of a longer wisp of smoke: half width and opacity at both ends. along: metres of the wisp before this
        /// piece, so that its billows run on from one piece to the next.</summary>
        internal void Wisp(Vector3 a, Vector3 b, float halfA, float halfB, float opacityA, float opacityB, Vector4 colour, float seed, float along)
        {
            if (Mathf.Max(opacityA, opacityB) < .004f) return;
            // The shader fades smoke by (1 - age) ^ 1.4.
            static float Age(float opacity) => 1f - Mathf.Pow(Mathf.Clamp(opacity, .0005f, .999f), 1f / 1.4f);
            colour.w = 1f;
            smoke.Add(new Beam
            {
                Head = Four(b, halfB), Tail = Four(a, halfA), Core = colour,
                Glow = new Vector4(Age(opacityB), Age(opacityA), seed, 2f + Mathf.Clamp(along, 0f, 800f) / 1000f)
            });
        }

        private static Vector4 Four(Vector3 p, float w) => new(p.x, p.y, p.z, w);

        internal void Draw(Camera camera)
        {
            smoke.Draw(camera);
            light.Draw(camera);
        }

        public void Dispose()
        {
            smoke.Dispose();
            light.Dispose();
        }
    }
}
