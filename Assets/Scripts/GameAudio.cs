using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// The one listener of the game, the limiter on the final mix and the interface sounds. Lives through menus and
    /// matches. Interface sounds ignore the pause.
    /// </summary>
    internal sealed class GameAudio : MonoBehaviour
    {
        private const string Preference = "rts.skirmish.";
        private static GameAudio instance;
        private AudioSource[] voices;
        private int next;

        internal static void Ensure()
        {
            if (instance != null) return;
            foreach (var other in FindObjectsByType<AudioListener>(FindObjectsInactive.Include)) Destroy(other);
            var holder = new GameObject("Game audio");
            DontDestroyOnLoad(holder);
            instance = holder.AddComponent<GameAudio>();
            holder.AddComponent<AudioListener>();
            holder.AddComponent<MixLimiter>();
            // The limiter filters the listener, so no source may sit on the same object.
            var speaker = new GameObject("Interface voices");
            speaker.transform.SetParent(holder.transform, false);
            instance.voices = new AudioSource[5];
            for (int i = 0; i < instance.voices.Length; i++)
            {
                var source = instance.voices[i] = speaker.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.ignoreListenerPause = true;
                source.priority = 0;
            }
            BattleAudio.EffectsVolume = PlayerPrefs.GetFloat(Preference + "effects", 1f);
            BattleAudio.AmbienceVolume = PlayerPrefs.GetFloat(Preference + "ambience", 1f);
        }

        /// <summary>An interface sound: a button, a selection, an order.</summary>
        internal static void Ui(string key, float gain = 1f)
        {
            Ensure();
            var sound = SoundBank.Find(key);
            if (sound == null) { BattleAudio.Missing.Add(key); return; }
            sound.Heard++;
            float now = Time.unscaledTime;
            if (now < sound.NextAt && sound.NextAt - now < 5f) return;
            sound.NextAt = now + sound.gap;
            var voice = instance.voices[instance.next];
            instance.next = (instance.next + 1) % instance.voices.Length;
            voice.clip = SoundBank.Pick(sound.Near, ref sound.LastNear, (uint)Random.Range(0, int.MaxValue));
            voice.pitch = 1f + Random.Range(-sound.pitch, sound.pitch);
            voice.volume = Mathf.Clamp01(sound.volume * gain * BattleAudio.EffectsVolume);
            voice.Play();
        }

        internal static void SetEffects(float value) => Save("effects", BattleAudio.EffectsVolume = value);
        internal static void SetAmbience(float value) => Save("ambience", BattleAudio.AmbienceVolume = value);
        private static void Save(string name, float value)
        {
            PlayerPrefs.SetFloat(Preference + name, value);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Keeps a crowded battle from clipping: gain drops within a millisecond when the sum gets too loud and comes back
    /// over a fifth of a second, with a soft ceiling for what is left.
    /// </summary>
    internal sealed class MixLimiter : MonoBehaviour
    {
        private const float Ceiling = .84f;
        private float gain = 1f, attack, release;
        internal static float Lowest = 1f, Peak;       // editor check
        internal static System.Action<float[], int> Tap;   // editor check: records the mix

        private void Awake()
        {
            float rate = AudioSettings.outputSampleRate;
            attack = 1f - Mathf.Exp(-1f / (.0008f * rate));
            release = 1f - Mathf.Exp(-1f / (.2f * rate));
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            float g = gain, lowest = Lowest, top = Peak;
            for (int i = 0; i < data.Length; i += channels)
            {
                float peak = 0f;
                for (int c = 0; c < channels; c++)
                {
                    float a = data[i + c];
                    if (a < 0f) a = -a;
                    if (a > peak) peak = a;
                }
                float want = peak > Ceiling ? Ceiling / peak : 1f;
                g += (want - g) * (want < g ? attack : release);
                for (int c = 0; c < channels; c++)
                {
                    float v = data[i + c] * g;
                    float a = v < 0f ? -v : v;
                    if (a > Ceiling)
                    {
                        float over = (a - Ceiling) / (1f - Ceiling);
                        a = Ceiling + (1f - Ceiling) * over / (1f + over);
                        v = v < 0f ? -a : a;
                    }
                    if (a > top) top = a;
                    data[i + c] = v;
                }
                if (g < lowest) lowest = g;
            }
            (gain, Lowest, Peak) = (g, lowest, top);
            Tap?.Invoke(data, channels);
        }
    }
}
