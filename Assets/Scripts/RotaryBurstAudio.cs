using UnityEngine;

namespace Rts.Ui
{
    internal static class RotaryBurstAudio
    {
        internal static AudioClip CreateClip()
        {
            const int sampleRate = 24000;
            const int rounds = 25;
            const float shotInterval = 1f / 30f;
            const float tail = .12f;
            var samples = new float[Mathf.CeilToInt(((rounds - 1) * shotInterval + tail) * sampleRate)];
            var noise = new System.Random(841);
            float bass = 0f;
            float body = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float time = i / (float)sampleRate;
                float white = (float)noise.NextDouble() * 2f - 1f;
                bass += (white - bass) * .045f;
                body += (white - body) * .32f;

                int shot = Mathf.Min(rounds - 1, (int)(time / shotInterval));
                float sinceShot = time - shot * shotInterval;
                float pulse = Mathf.Exp(-sinceShot * 76f);
                float report = Mathf.Sin(sinceShot * (Mathf.PI * 190f)) * Mathf.Exp(-sinceShot * 125f);
                float ring = Mathf.Sin(time * (Mathf.PI * 122f)) + .23f * Mathf.Sin(time * (Mathf.PI * 364f));
                float envelope = Mathf.Clamp01(time / .004f) * Mathf.Clamp01((samples.Length - i) / (.045f * sampleRate));
                samples[i] = envelope * (pulse * (body * .67f + white * .09f + report * .35f) + bass * .65f + ring * .075f);
            }
            var clip = AudioClip.Create("F1 rotary cannon burst", samples.Length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
