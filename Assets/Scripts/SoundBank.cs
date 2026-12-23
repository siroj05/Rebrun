using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// The sound list: Resources/Audio/bank.json (written by Tools/suara/bangun_suara.py) plus the clips next to it.
    /// Volumes, distances and which weapon or unit uses which sound are all in that file, so the mix can be tuned
    /// without touching code.
    /// </summary>
    internal static class SoundBank
    {
        internal enum Bus { Weapon, Blast, Motion, Works, Ambience, Ui }

        [Serializable]
        internal sealed class Sound
        {
            public string key, bus, tail;
            public string[] near, far;      // clip names; far = the same event heard from a distance
            public float volume = 1f;
            public float full = 30f;        // metres: full volume up to here ...
            public float range = 160f;      // ... silent from here on
            public float gap = .04f;        // seconds between two starts of this sound
            public float pitch = .04f;      // random pitch, plus or minus
            public float hold = .3f;        // automatic fire: silence after this long without a shot
            public int voices = 4;
            public float weight = 1f;       // who keeps a voice when they run out
            public bool loop;
            public float[] starts;          // automatic fire: seconds in the loop where a burst begins

            [NonSerialized] internal AudioClip[] Near, Far;
            [NonSerialized] internal Bus Group;
            [NonSerialized] internal Sound Tail;
            [NonSerialized] internal float NextAt;
            [NonSerialized] internal int LastNear = -1, LastFar = -1, Playing, Heard;
            internal bool Carries => range >= 240f;    // loud enough to be heard out of the fog
        }

        [Serializable] internal sealed class WeaponRow { public string weapon, fire, fire2, hit; }
        [Serializable] internal sealed class UnitRow { public string unit, idle, move, work, death, select; public float size = 1f; }
        [Serializable] internal sealed class PlaceRow { public string map, low, high, dry; public float dryFrom, dryTo; public string[] spots; }
        [Serializable] private sealed class Book { public Sound[] sounds; public WeaponRow[] weapons; public UnitRow[] units; public PlaceRow[] places; }

        private const string Folder = "Audio/";
        private static readonly Dictionary<string, Sound> sounds = new();
        private static readonly Dictionary<string, WeaponRow> weapons = new();
        private static readonly Dictionary<string, UnitRow> units = new();
        private static PlaceRow[] places = Array.Empty<PlaceRow>();
        private static bool read, loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            sounds.Clear(); weapons.Clear(); units.Clear();
            places = Array.Empty<PlaceRow>();
            read = loaded = false;
        }

        private static void Read()
        {
            if (read) return;
            read = true;
            var asset = Resources.Load<TextAsset>(Folder + "bank");
            if (asset == null) { Debug.LogWarning("Sound bank missing: Resources/Audio/bank.json"); return; }
            var book = JsonUtility.FromJson<Book>(asset.text);
            foreach (var s in book.sounds ?? Array.Empty<Sound>())
            {
                s.Group = Enum.TryParse(s.bus, true, out Bus bus) ? bus : Bus.Weapon;
                sounds[s.key] = s;
            }
            foreach (var s in sounds.Values)
                if (!string.IsNullOrEmpty(s.tail)) sounds.TryGetValue(s.tail, out s.Tail);
            foreach (var w in book.weapons ?? Array.Empty<WeaponRow>()) weapons[w.weapon] = w;
            foreach (var u in book.units ?? Array.Empty<UnitRow>()) units[u.unit] = u;
            places = book.places ?? Array.Empty<PlaceRow>();
        }

        private static void Load(Sound s)
        {
            if (s.Near != null) return;
            s.Near = Clips(s.near);
            s.Far = Clips(s.far);
        }

        private static AudioClip[] Clips(string[] names)
        {
            var list = new List<AudioClip>();
            foreach (string name in names ?? Array.Empty<string>())
            {
                var clip = Resources.Load<AudioClip>(Folder + name);
                if (clip != null) list.Add(clip);
                else Debug.LogWarning("Sound clip missing: " + name);
            }
            return list.ToArray();
        }

        /// <summary>Loads every battle clip (called while a match loads; the interface sounds load on first use).</summary>
        internal static void LoadAll()
        {
            Read();
            if (loaded) return;
            loaded = true;
            foreach (var s in sounds.Values) Load(s);
        }

        internal static Sound Find(string key)
        {
            Read();
            if (string.IsNullOrEmpty(key) || !sounds.TryGetValue(key, out var s)) return null;
            Load(s);
            return s.Near.Length == 0 && s.Far.Length == 0 ? null : s;
        }

        internal static WeaponRow Weapon(string name) { Read(); return weapons.TryGetValue(name, out var row) ? row : null; }
        internal static UnitRow Unit(string key) { Read(); return units.TryGetValue(key, out var row) ? row : null; }

        internal static PlaceRow Place(string map)
        {
            Read();
            return Array.Find(places, p => p.map == map) ?? Array.Find(places, p => p.map == "") ?? (places.Length > 0 ? places[0] : null);
        }

        internal static IEnumerable<Sound> All { get { Read(); return sounds.Values; } }

        /// <summary>A take of this sound, never the one played last.</summary>
        internal static AudioClip Pick(AudioClip[] takes, ref int last, uint random)
        {
            int n = takes.Length;
            if (n == 0) return null;
            int i = (int)(random % (uint)n);
            if (i == last && n > 1) i = (i + 1 + (int)(random / 7919u % (uint)(n - 1))) % n;
            last = i;
            return takes[i];
        }
    }
}
