using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    internal sealed class BuildingCycle
    {
        [Serializable] private sealed class Library { public Part[] parts; }
        [Serializable] private sealed class Part { public string name; public float duration; public Sample[] frames; }
        [Serializable] private sealed class Sample { public float t; public float[] matrix; }

        private readonly List<(Transform Piece, Tween[] Samples, float Duration, Vector3 RestOffset,
            Quaternion RestRotation)> parts = new();
        private const string ResourcesFolder = "Faction2/Models/";
        private static readonly Dictionary<string, Library> libraries = new();
        private float elapsed, previousFrame = -1;
        private bool active;

        private readonly struct Tween
        {
            internal readonly float Time;
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;
            internal Tween(Sample sample)
            {
                float[] m = sample.matrix;
                Time = sample.t;
                Position = new Vector3(m[12], m[13], m[14]);
                Rotation = Quaternion.LookRotation(new Vector3(m[8], m[9], m[10]), new Vector3(m[4], m[5], m[6]));
            }
        }

        internal static BuildingCycle Create(string key, IReadOnlyDictionary<string, Transform> pieces)
        {
            if (key != "pompa_minyak" && key != "ekstraktor_besi") return null;
            if (!libraries.TryGetValue(key, out var library))
            {
                var asset = Resources.Load<TextAsset>(ResourcesFolder + key.Replace('_', '-') + "-cycle");
                library = libraries[key] = asset == null ? null : JsonUtility.FromJson<Library>(asset.text);
            }
            if (library == null) return null;
            var cycle = new BuildingCycle();
            foreach (var part in library.parts)
            {
                if (!pieces.TryGetValue(part.name, out var piece)) continue;
                var samples = Array.ConvertAll(part.frames, sample => new Tween(sample));
                // Recoil flattens these meshes, so apply the authored transform relative to their bind pose.
                Quaternion invert = Quaternion.Inverse(samples[0].Rotation);
                Vector3 offset = invert * (piece.localPosition - samples[0].Position);
                cycle.parts.Add((piece, samples, part.duration, offset, invert * piece.localRotation));
            }
            return cycle;
        }

        internal void SetActive(bool next) => active = next;
        internal bool Active => active;

        internal void Present(float frame)
        {
            if (previousFrame >= 0 && active)
                elapsed += Mathf.Max(0, frame - previousFrame) / TrackedVehicleMotion.SampleRate;
            previousFrame = frame;
            foreach (var part in parts)
            {
                float phase = elapsed % part.Duration / part.Duration;
                Tween[] samples = part.Samples;
                int next = 1;
                while (next < samples.Length - 1 && samples[next].Time < phase) next++;
                Tween from = samples[next - 1], to = samples[next];
                float blend = Mathf.InverseLerp(from.Time, to.Time, phase);
                Vector3 position = Vector3.Lerp(from.Position, to.Position, blend);
                Quaternion rotation = Quaternion.Slerp(from.Rotation, to.Rotation, blend);
                part.Piece.SetLocalPositionAndRotation(position + rotation * part.RestOffset, rotation * part.RestRotation);
            }
        }
    }
}
