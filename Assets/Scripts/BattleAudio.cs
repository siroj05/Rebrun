using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Battle sound of one match: shots, hits, deaths, engines, buildings and the air of the map.
    /// Every source is flat (2D); volume and pan are worked out here from the camera's focus point and zoom, which is
    /// what the player looks at. Nothing is placed in the 3D scene, so the cost is one small loop per frame.
    /// Which clip plays when, and how loud, is in Resources/Audio/bank.json (SoundBank).
    /// </summary>
    internal sealed class BattleAudio : MonoBehaviour
    {
        internal enum Loops { Engines, Works, Beams }
        private static readonly int[] LoopLimit = { 4, 3, 2 };
        private const int Voices = 58, MaxFire = 10;

        private sealed class Voice
        {
            internal AudioSource Source;
            internal SoundBank.Sound Sound;
            internal Vector3 Point;
            internal float Gain;                 // of this event, before distance
            internal float Ends;                 // one-shots: clock when the clip is over
            internal float Fade = 1f, FadeStep;  // releasing when FadeStep > 0
            internal float Target = 1f, Swell = 1f, SwellStep = 4f;   // loops: volume follows Target
            internal float Pitch = 1f;
            internal float Level, Volume = -1f, Pan = 9f;
            internal int Key, Group = -1;
            internal bool Loop, Flat, Wanted;
        }

        private struct Wish
        {
            internal int Key;
            internal SoundBank.Sound Sound;
            internal Vector3 Point;
            internal float Gain, Pitch, Rank;
        }

        private sealed class Fire
        {
            internal SoundBank.Sound Sound;
            internal Voice Voice;
            internal Vector3 Point;
            internal float Last, Gain;
        }

        private readonly List<Voice> active = new(Voices);
        private readonly Stack<Voice> free = new(Voices);
        private readonly Wish[][] wishes = { new Wish[LoopLimit[0]], new Wish[LoopLimit[1]], new Wish[LoopLimit[2]] };
        private readonly int[] wished = new int[LoopLimit.Length];
        private readonly Dictionary<long, Fire> firing = new();
        private readonly Stack<Fire> spareFire = new();
        private readonly List<long> silent = new();

        private GalanganPathTest terrain;
        private SoundBank.PlaceRow place;
        private SoundBank.Sound[] spots = System.Array.Empty<SoundBank.Sound>();
        private Voice lowBed, dryBed, highBed, rumble;
        private Vector3 focus, side;
        private float zoom = 47f, lift, width = 1f;
        private float clock, duck = 1f, heat, nextSpot, liveAt = -1f;
        private uint seed = 2463534242;
        private bool paused;

        internal static float EffectsVolume = 1f, AmbienceVolume = 1f;

        // Editor check: what was asked for and what was heard.
        internal int Played { get; private set; }
        internal int Refused { get; private set; }
        internal int Busiest { get; private set; }
        internal int ActiveVoices => active.Count;
        internal static readonly HashSet<string> Missing = new();

        internal static BattleAudio Attach(GalanganPathTest terrain, string mapKey)
        {
            GameAudio.Ensure();
            SoundBank.LoadAll();
            var audio = terrain.gameObject.AddComponent<BattleAudio>();
            audio.terrain = terrain;
            audio.place = SoundBank.Place(mapKey);
            var holder = new GameObject("Battle voices").transform;
            holder.SetParent(terrain.transform, false);
            for (int i = 0; i < Voices; i++)
            {
                var source = holder.gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.dopplerLevel = 0f;
                source.bypassReverbZones = true;
                audio.free.Push(new Voice { Source = source });
            }
            if (audio.place != null && audio.place.spots != null)
                audio.spots = System.Array.FindAll(System.Array.ConvertAll(audio.place.spots, SoundBank.Find), s => s != null);
            return audio;
        }

        private uint Random()
        {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            return seed;
        }
        private float Random(float from, float to) => from + (to - from) * (Random() & 0xffffff) / 16777215f;

        /// <summary>The first units are in: the map's air fades in and events may sound.</summary>
        internal void Begin()
        {
            if (liveAt >= 0f) return;
            liveAt = clock;
            nextSpot = clock + Random(4f, 9f);
            lowBed = Bed(place?.low);
            dryBed = Bed(place?.dry);
            highBed = Bed(place?.high);
            rumble = Bed("gemuruh_perang");
        }

        private Voice Bed(string key)
        {
            var sound = SoundBank.Find(key);
            if (sound == null) return null;
            var voice = Take(sound, 9f);
            if (voice == null) return null;
            (voice.Loop, voice.Flat, voice.Target, voice.Swell, voice.SwellStep) = (true, true, 0f, 0f, .45f);
            sound.Heard++;
            Sound(voice, SoundBank.Pick(sound.Near, ref sound.LastNear, Random()), Random(0f, 1f));
            return voice;
        }

        internal void Pause(bool value)
        {
            paused = value;
            AudioListener.pause = value;
        }

        private void OnDestroy()
        {
            AudioListener.pause = false;
            foreach (var sound in SoundBank.All) (sound.Playing, sound.NextAt) = (0, 0f);
        }

        // ---------------------------------------------------------------- hearing

        private void Hear()
        {
            var view = terrain.View;
            if (view == null) return;
            focus = terrain.CameraFocus;
            zoom = Mathf.Max(1f, view.orthographicSize);
            // The ear rises with the zoom: from far up even the middle of the screen is distant.
            lift = zoom * .6f;
            width = zoom * Mathf.Max(1f, view.aspect);
            side = view.transform.right;
        }

        private float Distance(Vector3 point)
        {
            float x = point.x - focus.x, z = point.z - focus.z;
            return Mathf.Sqrt(x * x + z * z + lift * lift);
        }

        private static float Falloff(SoundBank.Sound sound, float distance)
        {
            if (distance <= sound.full) return 1f;
            if (distance >= sound.range) return 0f;
            float k = (sound.range - distance) / (sound.range - sound.full);
            return k * k;
        }

        // From about a third of its reach a sound is heard as its distant recording.
        private static bool IsFar(SoundBank.Sound sound, float distance) => distance > sound.full + (sound.range - sound.full) * .34f;

        private float BusLevel(SoundBank.Bus bus) => bus switch
        {
            SoundBank.Bus.Ambience => AmbienceVolume * (.35f + .65f * duck),
            SoundBank.Bus.Motion or SoundBank.Bus.Works => EffectsVolume * duck,
            SoundBank.Bus.Weapon => EffectsVolume * (.45f + .55f * duck),
            _ => EffectsVolume
        };

        private void Apply(Voice v)
        {
            float level = v.Gain * v.Fade;
            float pan = 0f;
            if (v.Loop) level *= v.Swell;
            if (!v.Flat)
            {
                level *= Falloff(v.Sound, Distance(v.Point));
                float x = v.Point.x - focus.x, z = v.Point.z - focus.z;
                pan = Mathf.Clamp((x * side.x + z * side.z) / width, -1f, 1f) * .72f;
            }
            else pan = v.Point.x;
            v.Level = level;
            float volume = Mathf.Clamp01(level * v.Sound.volume * BusLevel(v.Sound.Group));
            if (Mathf.Abs(volume - v.Volume) > .003f || volume == 0f && v.Volume != 0f) v.Source.volume = v.Volume = volume;
            if (Mathf.Abs(pan - v.Pan) > .01f) v.Source.panStereo = v.Pan = pan;
        }

        // ---------------------------------------------------------------- voices

        private Voice Take(SoundBank.Sound sound, float level)
        {
            Voice voice;
            if (free.Count > 0) voice = free.Pop();
            else
            {
                // All busy: the quietest one-shot gives way, if it matters less than the new sound.
                int worst = -1;
                float least = level * sound.weight;
                for (int i = 0; i < active.Count; i++)
                {
                    var v = active[i];
                    if (v.Loop) continue;
                    float worth = v.Level * v.Sound.weight * Mathf.Clamp01((v.Ends - clock) * 1.5f);
                    if (worth < least) (worst, least) = (i, worth);
                }
                if (worst < 0) return null;
                Release(worst);
                voice = free.Pop();
            }
            voice.Sound = sound;
            (voice.Gain, voice.Fade, voice.FadeStep, voice.Target, voice.Swell, voice.SwellStep) = (1f, 1f, 0f, 1f, 1f, 4f);
            (voice.Pitch, voice.Volume, voice.Pan, voice.Key, voice.Group) = (1f, -1f, 9f, 0, -1);
            (voice.Loop, voice.Flat, voice.Wanted, voice.Point) = (false, false, false, Vector3.zero);
            sound.Playing++;
            active.Add(voice);
            if (active.Count > Busiest) Busiest = active.Count;
            return voice;
        }

        private void Release(int index)
        {
            var voice = active[index];
            voice.Source.Stop();
            voice.Sound.Playing--;
            voice.Sound = null;
            active[index] = active[^1];
            active.RemoveAt(active.Count - 1);
            free.Push(voice);
        }

        private void Sound(Voice voice, AudioClip clip, float from = 0f)
        {
            voice.Source.clip = clip;
            voice.Source.loop = voice.Loop;
            voice.Source.pitch = voice.Pitch;
            voice.Source.priority = voice.Loop ? 40 : 128 - (int)Mathf.Clamp(voice.Sound.weight * 40f, 0f, 100f);
            Apply(voice);
            if (from > 0f && clip != null) voice.Source.timeSamples = Mathf.Min((int)(from * clip.samples), clip.samples - 1);
            voice.Source.Play();
            voice.Ends = voice.Loop ? float.MaxValue : clock + (clip != null ? clip.length : 0f) / voice.Pitch + .03f;
        }

        /// <summary>One event at a place on the map. seen = false: in the fog, only heavy guns and blasts carry, muffled.</summary>
        internal bool Play(SoundBank.Sound sound, Vector3 point, float gain = 1f, bool seen = true)
        {
            if (sound == null || paused || liveAt < 0f) return false;
            sound.Heard++;
            float distance = Distance(point);
            if (!seen)
            {
                if (!sound.Carries) return false;
                gain *= .32f;
            }
            float level = Falloff(sound, distance) * gain;
            if (level < .012f)
            {
                // Too far to hear by itself: it feeds the rumble of a battle somewhere else on the map.
                if (sound.Carries) heat = Mathf.Min(heat + .14f * sound.weight, 5f);
                return false;
            }
            if (clock < sound.NextAt) { Refused++; return false; }
            if (sound.Playing >= sound.voices && !Replace(sound, level)) { Refused++; return false; }
            bool far = sound.Far.Length > 0 && (sound.Near.Length == 0 || !seen || IsFar(sound, distance));
            var voice = Take(sound, level);
            if (voice == null) { Refused++; return false; }
            sound.NextAt = clock + sound.gap;
            voice.Point = point;
            voice.Gain = gain * Random(.86f, 1f);
            voice.Pitch = 1f + Random(-sound.pitch, sound.pitch);
            Sound(voice, far ? SoundBank.Pick(sound.Far, ref sound.LastFar, Random())
                : SoundBank.Pick(sound.Near, ref sound.LastNear, Random()));
            if (sound.Group == SoundBank.Bus.Blast && level > .3f) duck = Mathf.Min(duck, 1f - .55f * level * Mathf.Clamp01(sound.weight));
            Played++;
            return true;
        }

        // Too many of the same sound: the one nearest its end (or quietest) makes room.
        private bool Replace(SoundBank.Sound sound, float level)
        {
            int worst = -1;
            float least = level;
            for (int i = 0; i < active.Count; i++)
            {
                var v = active[i];
                if (v.Sound != sound || v.Loop) continue;
                float worth = v.Level * Mathf.Clamp01((v.Ends - clock) * 1.2f);
                if (worth < least) (worst, least) = (i, worth);
            }
            if (worst < 0) return false;
            Release(worst);
            return true;
        }

        /// <summary>Automatic fire: one loop per weapon while its shots keep coming, then its ring-out.</summary>
        internal void Automatic(long key, SoundBank.Sound sound, Vector3 point, float gain = 1f)
        {
            if (sound == null || paused || liveAt < 0f) return;
            if (!firing.TryGetValue(key, out var fire))
            {
                float distance = Distance(point);
                float level = Falloff(sound, distance) * gain;
                sound.Heard++;
                if (level < .02f) return;
                if (firing.Count >= MaxFire || sound.Playing >= sound.voices)
                {
                    // Give the loop of the faintest gun to a clearly louder one.
                    long faint = 0;
                    float least = level * .6f;
                    foreach (var pair in firing)
                    {
                        if (sound.Playing >= sound.voices && pair.Value.Sound != sound) continue;
                        float worth = pair.Value.Voice?.Level ?? 0f;
                        if (worth < least) (faint, least) = (pair.Key, worth);
                    }
                    if (faint == 0) { Refused++; return; }
                    Cease(faint, false);
                }
                var voice = Take(sound, level);
                if (voice == null) { Refused++; return; }
                fire = spareFire.Count > 0 ? spareFire.Pop() : new Fire();
                (fire.Sound, fire.Voice, fire.Gain) = (sound, voice, gain);
                (voice.Loop, voice.Point, voice.Gain) = (true, point, gain);
                voice.Pitch = 1f + Random(-sound.pitch, sound.pitch);
                var clip = sound.Far.Length > 0 && IsFar(sound, distance) ? SoundBank.Pick(sound.Far, ref sound.LastFar, Random())
                    : SoundBank.Pick(sound.Near, ref sound.LastNear, Random());
                float start = sound.starts != null && sound.starts.Length > 0 && clip != null
                    ? sound.starts[Random() % (uint)sound.starts.Length] / clip.length : 0f;
                Sound(voice, clip, start);
                firing[key] = fire;
                Played++;
            }
            fire.Last = clock;
            fire.Point = point;
            if (fire.Voice != null) fire.Voice.Point = point;
        }

        /// <summary>The last round of a burst: its ring-out starts with that shot, so the loop stops short of it.</summary>
        internal void EndAutomatic(long key)
        {
            if (firing.ContainsKey(key)) Cease(key, true, .012f);
        }

        private void Cease(long key, bool ring, float fade = .045f)
        {
            var fire = firing[key];
            firing.Remove(key);
            if (fire.Voice != null) fire.Voice.FadeStep = 1f / fade;
            if (ring && fire.Sound.Tail != null) Play(fire.Sound.Tail, fire.Point, fire.Gain);
            fire.Voice = null;
            fire.Sound = null;
            spareFire.Push(fire);
        }

        // ---------------------------------------------------------------- loops of units and buildings

        internal void BeginLoops() => System.Array.Clear(wished, 0, wished.Length);

        /// <summary>Asks for a loop this tick; only the loudest few of each kind get a voice.</summary>
        internal void Want(Loops kind, int key, SoundBank.Sound sound, Vector3 point, float gain, float pitch = 1f)
        {
            if (sound == null) return;
            float rank = Falloff(sound, Distance(point)) * gain;
            if (rank < .015f) return;
            sound.Heard++;
            int group = (int)kind;
            var list = wishes[group];
            for (int i = 0; i < active.Count; i++)
                if (active[i].Group == group && active[i].Key == key) { rank *= 1.35f; break; }   // no flicker between equals
            int at = wished[group];
            if (at < list.Length) wished[group]++;
            else
            {
                at = 0;
                for (int i = 1; i < list.Length; i++) if (list[i].Rank < list[at].Rank) at = i;
                if (list[at].Rank >= rank) return;
            }
            list[at] = new Wish { Key = key, Sound = sound, Point = point, Gain = gain, Pitch = pitch, Rank = rank };
        }

        internal void EndLoops()
        {
            if (paused || liveAt < 0f) return;
            foreach (var v in active) v.Wanted = v.Group < 0;
            for (int group = 0; group < wishes.Length; group++)
                for (int n = 0; n < wished[group]; n++)
                {
                    ref var wish = ref wishes[group][n];
                    Voice voice = null;
                    foreach (var v in active)
                        if (v.Group == group && v.Key == wish.Key && v.Sound == wish.Sound && v.FadeStep <= 0f) { voice = v; break; }
                    if (voice == null)
                    {
                        voice = Take(wish.Sound, wish.Rank * 2f);
                        if (voice == null) continue;
                        (voice.Loop, voice.Group, voice.Key, voice.Swell) = (true, group, wish.Key, 0f);
                        voice.Point = wish.Point;
                        voice.Pitch = wish.Pitch;
                        Sound(voice, SoundBank.Pick(wish.Sound.Near, ref wish.Sound.LastNear, Random()), Random(0f, .98f));
                        Played++;
                    }
                    voice.Wanted = true;
                    voice.Point = wish.Point;
                    voice.Target = wish.Gain;
                    if (Mathf.Abs(wish.Pitch - voice.Pitch) > .004f)
                        voice.Source.pitch = voice.Pitch = Mathf.MoveTowards(voice.Pitch, wish.Pitch, .035f);
                }
            foreach (var v in active)
                if (!v.Wanted && v.FadeStep <= 0f) v.FadeStep = 1f / .4f;
        }

        // ---------------------------------------------------------------- per frame

        private static readonly Unity.Profiling.ProfilerMarker MarkMix = new("RTS.SoundMix");

        private void LateUpdate()
        {
            using var mark = MarkMix.Auto();
            Hear();
            if (paused) return;
            float dt = Time.unscaledDeltaTime;
            clock += dt;
            duck = Mathf.MoveTowards(duck, 1f, dt / .9f);
            heat *= Mathf.Exp(-dt / 4.5f);
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var v = active[i];
                if (!v.Loop && clock >= v.Ends) { Release(i); continue; }
                if (v.FadeStep > 0f)
                {
                    v.Fade -= dt * v.FadeStep;
                    if (v.Fade <= 0f) { v.Fade = 0f; v.Source.volume = 0f; Release(i); continue; }
                }
                if (v.Loop && v.Swell != v.Target) v.Swell = Mathf.MoveTowards(v.Swell, v.Target, dt * v.SwellStep);
                Apply(v);
            }
            if (firing.Count > 0)
            {
                silent.Clear();
                foreach (var pair in firing)
                    if (clock - pair.Value.Last > pair.Value.Sound.hold) silent.Add(pair.Key);
                foreach (long key in silent) Cease(key, true);
            }
            if (liveAt >= 0f) Air();
        }

        // Close to the ground: grass, birds, the odd gust. High up: mostly wind. A battle out of earshot: a far rumble.
        private void Air()
        {
            float high = Mathf.Clamp01(Mathf.InverseLerp(Mathf.Log(35f), Mathf.Log(320f), Mathf.Log(zoom)));
            float dry = dryBed == null ? 0f : Mathf.InverseLerp(place.dryFrom, place.dryTo, focus.z);
            if (lowBed != null) lowBed.Target = (1f - .82f * high) * Mathf.Sqrt(1f - dry);
            if (dryBed != null) dryBed.Target = (1f - .82f * high) * Mathf.Sqrt(dry);
            if (highBed != null) highBed.Target = .18f + .82f * high;
            if (rumble != null) rumble.Target = Mathf.Clamp01(heat / 2.4f);
            if (clock < nextSpot || spots.Length == 0) return;
            nextSpot = clock + Random(5f, 17f);
            var spot = spots[Random() % (uint)spots.Length];
            if (spot.Playing >= spot.voices || clock < spot.NextAt) return;
            float level = (1f - .75f * high) * Random(.45f, 1f);
            var voice = Take(spot, level * .5f);
            if (voice == null) return;
            spot.NextAt = clock + spot.gap;
            (voice.Flat, voice.Gain, voice.Point) = (true, level, new Vector3(Random(-.75f, .75f), 0f, 0f));
            voice.Pitch = 1f + Random(-spot.pitch, spot.pitch);
            Sound(voice, SoundBank.Pick(spot.Near, ref spot.LastNear, Random()));
            spot.Heard++;
        }
    }
}
