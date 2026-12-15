using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    // Plays the same baked infantry clips on one regular Recoil unit.
    internal sealed class SoloInfantryMotion : MonoBehaviour
    {
        private SquadTroopers.ClipSet clips;
        private SquadTroopers.Clip current;
        private Transform body;
        private Transform[] parts;
        private Vector3[] previousPositions;
        private Quaternion[] previousRotations;
        private float time, transition, speed, fireTime, hitTime;
        private bool detached;
        internal bool Aiming { get; set; }
        internal bool Dying { get; set; }

        internal void Configure(Dictionary<string, Transform> modelParts, string model, float moveSpeed)
        {
            clips = SquadTroopers.Load(model);
            if (clips == null || !modelParts.TryGetValue("akar", out body))
            {
                Debug.LogWarning("Solo infantry clips or root missing for " + model);
                clips = null;
                return;
            }
            speed = moveSpeed;
            parts = new Transform[clips.Pieces.Length];
            previousPositions = new Vector3[parts.Length];
            previousRotations = new Quaternion[parts.Length];
            for (int i = 0; i < parts.Length; i++) modelParts.TryGetValue(clips.Pieces[i], out parts[i]);
        }

        internal void Fire()
        {
            if (clips != null && clips.Clips.TryGetValue("fire", out var fire))
            {
                fireTime = fire.Length;
                if (current == fire) time = 0f;
            }
        }

        internal void Hit()
        {
            if (clips != null && clips.Clips.TryGetValue("hit", out var hit))
                hitTime = hit.Length;
        }

        internal void Present(float deltaTime, bool moving, bool built)
        {
            if (clips == null) return;
            string state = Dying ? "death_a" : !built ? "idle" : fireTime > 0f ? "fire"
                : hitTime > 0f ? "hit" : Aiming ? "aim" : moving ? "run" : "idle";
            if (!clips.Clips.TryGetValue(state, out var clip)) return;
            if (clip != current)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i] == null) continue;
                    previousPositions[i] = parts[i].localPosition;
                    previousRotations[i] = parts[i].localRotation;
                }
                transition = current == null ? 1f : 0f;
                current = clip;
                time = 0f;
            }

            float pacing = clip.Speed > 0f ? speed / clip.Speed : 1f;
            time += deltaTime * pacing;
            bool loop = clip.Loop && state != "fire";
            float sample = loop && clip.Length > 0f ? time % clip.Length : Mathf.Min(time, clip.Length);
            sample *= clip.Fps;
            int first = Mathf.Clamp(Mathf.FloorToInt(sample), 0, clip.Frames - 1);
            int second = Mathf.Min(first + 1, clip.Frames - 1);
            float fraction = Mathf.Clamp01(sample - first);
            transition = Mathf.MoveTowards(transition, 1f, deltaTime / .1f);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                var position = Vector3.Lerp(clip.Position[i][first], clip.Position[i][second], fraction);
                var rotation = Quaternion.Slerp(clip.Rotation[i][first], clip.Rotation[i][second], fraction);
                parts[i].SetLocalPositionAndRotation(
                    Vector3.Lerp(previousPositions[i], body.localPosition + body.localRotation * position, transition),
                    Quaternion.Slerp(previousRotations[i], body.localRotation * rotation, transition));
            }
            fireTime = Mathf.Max(0f, fireTime - deltaTime);
            hitTime = Mathf.Max(0f, hitTime - deltaTime);
        }

        internal void PlayDeath()
        {
            detached = true;
            Destroy(gameObject, 4f);
        }

        private void LateUpdate()
        {
            if (detached) Present(Time.deltaTime, false, true);
        }
    }
}
