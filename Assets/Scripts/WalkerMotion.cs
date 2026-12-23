using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    internal sealed class WalkerMotion : MonoBehaviour
    {
        internal sealed class Rig
        {
            internal float Stride;
            internal readonly Dictionary<string, float[]> Joints = new();
        }

        internal readonly struct Binding
        {
            internal readonly string Parent;
            internal readonly Vector3 RestOffset;
            internal Binding(string parent, Vector3 restOffset) => (Parent, RestOffset) = (parent, restOffset);
        }

        private readonly List<(Transform Part, Transform Parent, Vector3 Offset, float[] Pitch)> legs = new();
        private Vector3 previous;
        private double distance;
        private float stride, weight;
        private bool useUnity;

        internal IEnumerable<Transform> DriveParts
        {
            get
            {
                foreach (var joint in legs) yield return joint.Part;
            }
        }

        internal void Configure(Rig rig, IReadOnlyDictionary<string, Binding> bind,
            IReadOnlyDictionary<string, Transform> parts, bool local)
        {
            stride = rig.Stride;
            var added = new HashSet<string>();
            void Add(string name)
            {
                if (!added.Add(name)) return;
                var entry = bind[name];
                var parentName = entry.Parent;
                if (parentName != null && rig.Joints.ContainsKey(parentName)) Add(parentName);
                legs.Add((parts[name], parentName == null ? null : parts[parentName],
                    entry.RestOffset, rig.Joints[name]));
            }
            foreach (var joint in rig.Joints.Keys) Add(joint);
            SetMode(local);
        }

        internal void SetMode(bool local)
        {
            useUnity = local;
            previous = transform.position;
            distance = 0;
            weight = 0;
        }

        internal void Present(float deltaTime, bool draw = true)
        {
            if (!useUnity) return;
            Vector3 travel = transform.position - previous;
            previous = transform.position;
            float step = new Vector2(travel.x, travel.z).magnitude;
            distance += step;
            bool moving = deltaTime > 0 && step / deltaTime > .05625f;
            weight = Mathf.MoveTowards(weight, moving ? 1f : 0f, deltaTime * (moving ? 5.1f : 3.9f));
            if (!draw) return;
            float phase = (float)(distance % stride / stride);
            foreach (var joint in legs)
            {
                float pitch = 0f;
                var samples = joint.Pitch;
                if (samples.Length >= 3)
                {
                    float at = phase * (samples.Length - 2);
                    int index = Math.Min(samples.Length - 3, (int)at);
                    float motion = Mathf.Lerp(samples[index + 1], samples[index + 2], at - index);
                    pitch = Mathf.Lerp(samples[0], motion, weight) * Mathf.Rad2Deg;
                }

                // Runtime pieces are flattened. Compose the authored local pose
                // with the parent's model-space pose after its update.
                Quaternion parentRotation = joint.Parent == null ? Quaternion.identity : joint.Parent.localRotation;
                Vector3 parentPosition = joint.Parent == null ? Vector3.zero : joint.Parent.localPosition;
                joint.Part.SetLocalPositionAndRotation(parentPosition + parentRotation * joint.Offset,
                    parentRotation * Quaternion.AngleAxis(pitch, Vector3.right));
            }
        }
    }
}
