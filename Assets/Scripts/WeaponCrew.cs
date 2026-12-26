using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// A squad that serves one heavy gun together (Machine Gun Team F2, user 2026-12-26). Recoil decides where the squad
    /// stands, which way it and the gun point, how far the gun is set up and who does what (REGUAWAK,
    /// Tools/recoil_awak.lua). Drawn here are the men and the gun, with the poses and formulas of the Blender demo
    /// (blender-assets/regu-senapan-mesin-f2: gerak.py, sendiri.py, ekspor_regu.py). Health, blasts, icons and mouse hits
    /// stay those of any other squad.
    /// All poses live in the squad's frame: origin on the ground under the gun's yoke, z ahead, x to the right, leaned with the
    /// ground between the two carriers. Bodies come from the clips. Feet stand on the map: they leave it only for a step, so
    /// they never slide while the squad walks a curve, turns, or swings the gun. Hands are drawn to the grips afterwards.
    /// </summary>
    internal sealed partial class SquadTroopers
    {
        // Demo formulas are in Blender's axes (x right, y ahead, z up, degrees); these three put them into Unity's.
        private static Quaternion Rx(float a) => Quaternion.AngleAxis(-a, Vector3.right);
        private static Quaternion Ry(float a) => Quaternion.AngleAxis(-a, Vector3.forward);
        private static Quaternion Rz(float a) => Quaternion.AngleAxis(-a, Vector3.up);
        private static Vector3 V(float x, float y, float z) => new(x, z, y);

        // ------------------------------------------------------------------ poses from the demo

        [Serializable] private sealed class CrewClipData
        {
            public string name; public int frames; public float fps, speed, stride; public bool loop; public float[] hip, sendi, kaki;
        }
        [Serializable] private sealed class CrewManData { public string name; public CrewClipData[] clips; }
        [Serializable] private sealed class CrewFile
        {
            public string[] names, parents; public float[] rest, basis, yaws, pitches, pitchesSolo; public CrewManData[] men;
        }

        private const int Bones = 18;
        private const float Thigh = .47945f, Shin = .37195f;

        // One clip of one man. Joint = turn of each piece on the one it hangs on; Hip and Ankle in the squad's frame.
        private sealed class Motion
        {
            internal int Frames, Samples;
            internal float Fps, Stride;
            internal bool Loop;
            internal Vector3[] Hip, Ankle;
            internal Quaternion[] Joint, Sole;
            internal bool[] Down;             // [sample * 2 + side] the foot stands on the ground
            internal float[] Travel;          // ahead of the middle of its stance, by the walk alone (without the roll of the foot); walks only
            internal int[] ToDown, SinceDown; // samples until it stands again, forwards and backwards
            internal float Length => (Frames - 1) / Fps;
        }

        private sealed class ManSet { internal Motion Stand, Walk, Raise, Ready, Aim, Drag; }

        private sealed class CrewSet
        {
            internal string[] Pieces;
            internal int[] Parents;
            internal Vector3[] Seat;          // where a piece sits on the one it hangs on
            internal Quaternion[] Unpack;     // the pose baked into the packed mesh, inverted
            internal float[] Yaws, Pitches, PitchesAlone;
            internal ManSet[] Men;            // front, gunner, third man, alone
        }

        private static readonly Dictionary<string, CrewSet> CrewCache = new();
        // Under the sole of the packed soldier, from the ankle.
        private static readonly Vector3[] SolePoints =
        {
            V(-.1204f, .2786f, -.3139f), V(.1204f, .2786f, -.3139f), V(-.1204f, -.3302f, -.3139f), V(.1204f, -.3302f, -.3139f),
            V(-.1247f, .2881f, -.2946f), V(.1247f, .2881f, -.2946f), V(-.1247f, -.3376f, -.2946f), V(.1247f, -.3376f, -.2946f)
        };

        private static Quaternion Quat(float[] v, int at) => new(v[at], v[at + 1], v[at + 2], v[at + 3]);
        private static Vector3 Vec(float[] v, int at) => new(v[at], v[at + 1], v[at + 2]);

        private static CrewSet LoadCrew(string gun)
        {
            if (CrewCache.TryGetValue(gun, out var cached)) return cached;
            var source = Resources.Load<TextAsset>("Faction2/Squads/regu-" + gun.Replace('_', '-'));
            if (source == null) return CrewCache[gun] = null;
            var file = JsonUtility.FromJson<CrewFile>(source.text);
            var set = new CrewSet
            {
                Pieces = file.names, Parents = Array.ConvertAll(file.parents, p => Array.IndexOf(file.names, p)),
                Seat = new Vector3[Bones], Unpack = new Quaternion[Bones], Men = new ManSet[file.men.Length],
                Yaws = file.yaws, Pitches = file.pitches, PitchesAlone = file.pitchesSolo
            };
            for (int p = 0; p < Bones; p++)
            {
                int parent = set.Parents[p];
                set.Seat[p] = Vec(file.rest, p * 3) - (parent < 0 ? Vector3.zero : Vec(file.rest, parent * 3));
                set.Unpack[p] = Quaternion.Inverse(Quat(file.basis, p * 4));
            }
            for (int m = 0; m < file.men.Length; m++)
            {
                Motion Get(string name)
                {
                    var data = Array.Find(file.men[m].clips, c => c.name == name);
                    if (data == null) return null;
                    var motion = new Motion
                    {
                        Frames = data.frames, Fps = data.fps, Loop = data.loop, Stride = data.stride, Samples = data.kaki.Length / 14,
                        Hip = new Vector3[data.frames], Joint = new Quaternion[data.frames * Bones]
                    };
                    for (int f = 0; f < data.frames; f++) motion.Hip[f] = Vec(data.hip, f * 3);
                    for (int i = 0; i < motion.Joint.Length; i++) motion.Joint[i] = Quat(data.sendi, i * 4).normalized;
                    int feet = motion.Samples * 2;
                    (motion.Ankle, motion.Sole, motion.Down) = (new Vector3[feet], new Quaternion[feet], new bool[feet]);
                    (motion.ToDown, motion.SinceDown) = (new int[feet], new int[feet]);
                    for (int i = 0; i < feet; i++)
                    {
                        motion.Ankle[i] = Vec(data.kaki, i * 7);
                        motion.Sole[i] = Quat(data.kaki, i * 7 + 3).normalized;
                        float low = float.MaxValue;
                        foreach (var point in SolePoints) low = Mathf.Min(low, (motion.Ankle[i] + motion.Sole[i] * point).y);
                        motion.Down[i] = low < .004f;
                    }
                    int ring = motion.Loop ? motion.Samples - 1 : motion.Samples;
                    for (int i = 0; i < feet; i++)
                        for (int way = 1; way >= -1; way -= 2)
                        {
                            int n = 0, at = i / 2;
                            while (n < ring && !motion.Down[at * 2 + (i & 1)])
                            {
                                at += way;
                                if (motion.Loop) at = (at + ring) % ring;
                                else if (at < 0 || at >= ring) break;
                                n++;
                            }
                            (way > 0 ? motion.ToDown : motion.SinceDown)[i] = n;
                        }
                    if (motion.Loop && motion.Stride > 0f) motion.Travel = Travels(motion);
                    return motion;
                }
                set.Men[m] = new ManSet
                {
                    Stand = Get("diam"), Walk = Get("jalan"), Raise = Get("pasang"), Ready = Get("siap"), Aim = Get("bidik"), Drag = Get("seret")
                };
            }
            return CrewCache[gun] = set;
        }

        // While a foot stands the walk carries the man past it: from half a stance ahead of him to half a stance behind. In the air it
        // comes back, starting and ending at the speed of the ground.
        private static float[] Travels(Motion m)
        {
            int ring = m.Samples - 1;
            var travel = new float[m.Samples * 2];
            for (int side = 0; side < 2; side++)
            {
                int first = 0, stands = 0;
                for (int i = 0; i < ring; i++)
                {
                    if (!m.Down[i * 2 + side]) continue;
                    stands++;
                    if (!m.Down[(i + ring - 1) % ring * 2 + side]) first = i;
                }
                float half = (stands - 1) * .5f / ring * m.Stride, air = ring - stands + 1, pull = -m.Stride * air / ring;
                for (int n = 0; n < ring; n++)
                {
                    float at;
                    if (n < stands) at = half - (float)n / ring * m.Stride;
                    else
                    {
                        float u = (n - stands + 1) / air, u2 = u * u, u3 = u2 * u;
                        at = -half * (2f * u3 - 3f * u2 + 1f) + half * (3f * u2 - 2f * u3) + pull * (u3 - 2f * u2 + u + u3 - u2);
                    }
                    travel[(first + n) % ring * 2 + side] = at;
                }
                travel[ring * 2 + side] = travel[side];
            }
            return travel;
        }

        // ------------------------------------------------------------------ what Recoil says

        private struct Orders
        {
            internal Vector3 At;                       // on the map, under the gun's yoke
            internal float Yaw, Raised, Swing, Pitch;  // degrees; Raised in seconds of setting up; Pitch against the horizon
            internal float Hand, Tuck;                 // frames left of a man taking another's place; third man close to the gun
            internal int Front, Gunner, Third;         // trooper, -1 = nobody
            internal int From;                         // role the man in transit had
        }

        private const int FrontMan = 0, Gunner = 1, ThirdMan = 2, Alone = 3;
        private const float Setup = 2.8f, SetupAlone = 1.6f;
        private static float HandTime(int from) => from == FrontMan ? 66f : 48f;   // frames

        // Everything drawn of one man that the clips do not hold.
        private sealed class Man
        {
            internal int Index, Role = -1, Source = -1;
            internal bool Fresh = true, Transit, OnPath;   // Fresh: nothing drawn yet, or not for a while. OnPath: feet follow a clip
            internal Motion Path;                          // which clip
            internal float Stride;                         // of a man changing places
            internal bool Armed;                           // that man still has his rifle
            internal readonly Quaternion[] Joint = new Quaternion[Bones], Held = new Quaternion[Bones];
            internal Vector3 Hip, HeldHip;
            internal float HeldAt = -100f, HeldFor = .25f, Busy;
            internal Vector3 Place, Way, Tread = Vector3.forward;   // on the map; metres a second seen from the squad's heading; the same as a share of the pace
            internal readonly Foot[] Feet = { new(), new() };
        }

        // A foot on the map. At.y is its height over the ground.
        private sealed class Foot
        {
            internal Vector3 At, From, To, Bow, Off, Tread = Vector3.forward;
            internal Quaternion Turn = Quaternion.identity, FromTurn, ToTurn;
            internal float Began = -1f, Takes, OffYaw, Wide;
            internal bool Flying, Early, Stay;   // Stay: the clip has it in the air, but the other one has to come down first
        }

        private sealed class Crew
        {
            internal CrewSet Set;
            internal Trooper Gun;                      // the gun's pieces, held like a trooper so that it can blow up like one
            internal Dictionary<string, int> Piece = new();
            internal Vector3 Origin;                   // Unity's map origin, in metres of Recoil's map
            internal Orders Before, Now, At;
            internal bool Known;
            internal int Frame = -1;
            internal string Text;
            internal readonly List<Man> Men = new();
            // The squad's frame as drawn.
            internal Vector3 Ground, LastCentre;
            internal Quaternion Turn = Quaternion.identity;
            internal float Slope, Roll, Yaw, Turned, LastSwing, Spin, Height = float.NaN;   // Turned: degrees since the last frame
            internal float Phase = .55f, LastPhase, LastRaised, Walk, Drag, Pace;   // Pace: speed the walk is played at
            internal Vector3 Drift;                    // speed of the squad's centre
            internal bool Walking;
            internal float ReadyAt, GoneAt = -1f, MissingAt = -10f, AloneAt = -10f, BoxAt = -10f;
            internal bool Lone, FrontMissing, RearMissing, Posed;
            internal int Box = -1;                     // 0 on the third man's back or where he set it down, 1 under the gun
            internal bool Grounded;                    // the box stands on the ground from an earlier third man
            internal float Belt;
            internal readonly List<float> Shots = new();
            internal int Fired;
            internal Vector3[] PieceAt, HeldAt;        // gun pieces in the squad's frame
            internal Quaternion[] PieceTurn, HeldTurn;
            internal Vector3 Muzzle, MuzzleWay;
            internal Vector3[] Grip = new Vector3[4];  // right and left hand of the front man, right and left hand of the gunner
            internal float Miss;
        }

        private Crew crew;   // null = an ordinary squad

        /// <summary>This squad serves a gun: call after Configure. False without the gun's motion file.</summary>
        internal bool Serve(string key, GameObject prefab, Func<Material, Material> team, Vector3 mapOrigin)
        {
            var set = LoadCrew(key);
            if (set == null) { Log($"crew FAILED: no motion for {key}"); return false; }
            var body = Instantiate(prefab, transform);
            body.name = "Gun";
            body.SetActive(true);
            var skin = Skin(body, prefab, team);
            if (skin == null)
                foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>())
                    renderer.sharedMaterials = Array.ConvertAll(renderer.sharedMaterials, m => team(m));
            var names = new List<string>();
            foreach (Transform part in prefab.transform) if (part.GetComponent<MeshFilter>() != null) names.Add(part.name);
            var kit = new Kit { Key = key, Set = new ClipSet { Pieces = names.ToArray() }, Explodes = true };
            Measure(kit, prefab.transform);
            crew = new Crew
            {
                Set = set, Origin = mapOrigin,
                Gun = new Trooper { K = kit, Root = body.transform, Parts = names.ConvertAll(n => body.transform.Find(n)).ToArray(), Skin = skin },
                PieceAt = new Vector3[names.Count], HeldAt = new Vector3[names.Count],
                PieceTurn = new Quaternion[names.Count], HeldTurn = new Quaternion[names.Count]
            };
            for (int i = 0; i < names.Count; i++) crew.Piece[names[i]] = i;
            for (int i = 0; i < troopers.Count; i++) crew.Men.Add(new Man { Index = i });
            body.SetActive(false);
            Log($"crew of {key}: {names.Count} pieces");
            return true;
        }

        /// <summary>Ground area of a crew round its unit's centre: click box and ring.</summary>
        internal static Rect CrewFootprint => Rect.MinMaxRect(-.9f, -1.7f, 2.5f, 2.5f);

        /// <summary>REGUAWAK: x,z (elmos), yaw, seconds of setting up, gun yaw and pitch, slots of front man, gunner and third man,
        /// frames left of a change of places, the role that man had, third man close to the gun.</summary>
        internal void Crewed(string text)
        {
            if (crew == null) return;
            if (text == crew.Text) { (crew.Before, crew.Frame) = (crew.Now, SquadLog.Frame); return; }   // it stands still
            crew.Text = text;
            var p = text.Split(',');
            if (p.Length < 10 || p[6].Length < 3) return;
            float F(int i) => float.Parse(p[i], CultureInfo.InvariantCulture);
            int Slot(int i) => p[6][i] is >= '0' and <= '9' ? p[6][i] - '0' : -1;
            var o = new Orders
            {
                At = new Vector3(F(0) / 8f, 0f, F(1) / 8f) + crew.Origin, Yaw = F(2), Raised = F(3), Swing = F(4), Pitch = F(5),
                Front = Slot(0), Gunner = Slot(1), Third = Slot(2), Hand = F(7), Tuck = F(9),
                From = p[8] == "front" ? FrontMan : p[8] == "gunner" ? Gunner : ThirdMan
            };
            crew.Before = crew.Known ? crew.Now : o;
            (crew.Now, crew.Known, crew.Frame) = (o, true, SquadLog.Frame);
        }

        /// <summary>Editor check: where the gun is and what its crew does.</summary>
        internal (bool Known, Vector3 Muzzle, Vector3 Way, float Raised, string Roles, Transform[] Gun, Vector3 Ground, Quaternion Turn, float Tuck) TestCrew()
        {
            static string Slot(int n) => n < 0 ? "-" : n.ToString();
            return crew == null ? default : (crew.Known, crew.Muzzle, crew.MuzzleWay, crew.At.Raised, Slot(crew.At.Front) + Slot(crew.At.Gunner) + Slot(crew.At.Third),
                crew.Gun.Parts, crew.Ground, crew.Turn, crew.At.Tuck);
        }

        /// <summary>Editor check: the clip and frame the men are in; Mixed while anything else is laid over it.</summary>
        internal (string Clip, float Frame, bool Mixed) TestCrewClip()
        {
            var c = crew;
            var o = c.At;
            bool mixed = !c.Posed || o.Hand > 0f || c.Drag > 0f || Mathf.Abs(o.Swing) > .01f || clock - Mathf.Max(c.AloneAt, c.BoxAt, c.MissingAt) < 1.6f
                || c.Shots.Count > 0 && clock - c.Shots[^1] < .3f;
            foreach (var man in c.Men) mixed |= man.Fresh || clock - man.HeldAt < man.HeldFor;
            var set = c.Set.Men[FrontMan];
            if (o.Raised <= 0f)
                return c.Walk >= 1f ? ("jalan", Mathf.Repeat(c.Phase, 1f) * (set.Walk.Frames - 1), mixed)
                    : ("diam", Mathf.Repeat(clock, Breath) * set.Stand.Fps, mixed || c.Walk > 0f);
            return o.Raised < Full() ? ("pasang", o.Raised * set.Raise.Fps, mixed) : ("siap", Mathf.Repeat(clock - c.ReadyAt, Breath) * set.Ready.Fps, mixed);
        }

        internal float TestClock => clock;

        /// <summary>Editor check: furthest a palm was from its grip since the last call, and furthest a foot stands from its place in the clip.</summary>
        internal (float Hands, float Feet) TestReach()
        {
            float feet = 0f;
            foreach (var man in crew.Men) if (man.OnPath) foreach (var foot in man.Feet) feet = Mathf.Max(feet, Flat(foot.Off).magnitude);
            float hands = crew.Miss;
            crew.Miss = 0f;
            return (hands, feet);
        }

        /// <summary>Editor check: the squad and every man's hips and feet this frame, for a table.</summary>
        internal string TestLine()
        {
            var c = crew;
            var (clip, frame, mixed) = TestCrewClip();
            var line = new System.Text.StringBuilder();
            void Add(params float[] values) { foreach (float v in values) line.Append(',').Append(v.ToString("0.####", CultureInfo.InvariantCulture)); }
            line.Append(clip);
            Add(frame, mixed ? 1 : 0, c.At.Raised, c.Walk, c.Walking ? 1 : 0, c.Phase, c.Pace, c.Spin, c.Yaw, squadVelocity.magnitude, c.Ground.x, c.Ground.z, c.At.Tuck);
            for (int i = 0; i < 3; i++)
            {
                var man = i < c.Men.Count ? c.Men[i] : null;
                if (man == null || man.Role < 0) { for (int k = 0; k < 19; k++) line.Append(','); continue; }
                Vector3 hip = InWorld(man.Hip);
                Add(man.Role, man.Fresh ? 1 : 0, hip.x, hip.y, hip.z, man.Tread.x, man.Tread.z);
                foreach (var foot in man.Feet) Add(foot.At.x, foot.At.y, foot.At.z, foot.Off.x, foot.Off.z, foot.Early ? 2 : foot.Flying ? 1 : 0);
            }
            return line.ToString();
        }

        /// <summary>Editor check: ground of this height everywhere under every crew, and no aiming, as in the demo.</summary>
        internal static float? TestLevel;
        private float Level(Vector3 at) => TestLevel ?? surface(at);

        private Vector3 InWorld(Vector3 p) => crew.Ground + crew.Turn * p;

        // ------------------------------------------------------------------ one frame

        private static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }
        private static float Ease(float t, float a, float b) => Ease((t - a) / (b - a));

        // Returns false when nothing is left to draw.
        private void StepCrew(float dt, bool shown)
        {
            var c = crew;
            bool any = false;
            foreach (var t in troopers) any |= t.Alive;
            c.Gun.Root.gameObject.SetActive(shown && c.Known && (any || c.GoneAt < 0f || clock - c.GoneAt <= CorpseTime + SinkTime));
            if (!c.Known)
            {
                foreach (var t in troopers) if (t.Alive) t.Root.gameObject.SetActive(false);   // Recoil's first word comes with the next frame
                return;
            }
            if (!any) { GunGone(dt); return; }
            if (c.GoneAt >= 0f) { c.GoneAt = -1f; Reassemble(c.Gun); }
            float s = c.Frame == SquadLog.Frame ? Blend : 1f;
            c.At = c.Now;
            c.At.At = Vector3.Lerp(c.Before.At, c.Now.At, s);
            c.At.Yaw = Mathf.LerpAngle(c.Before.Yaw, c.Now.Yaw, s);
            c.At.Swing = Mathf.Lerp(c.Before.Swing, c.Now.Swing, s);
            c.At.Pitch = Mathf.Lerp(c.Before.Pitch, c.Now.Pitch, s);
            c.At.Tuck = Mathf.Lerp(c.Before.Tuck, c.Now.Tuck, s);
            // The clock of setting up runs at another rate for the last man: no mixing across that change.
            bool lone = c.Now.Front < 0;
            if (lone == c.Before.Front < 0) c.At.Raised = Mathf.Lerp(c.Before.Raised, c.Now.Raised, s);
            c.At.Hand = c.Now.Hand > 0f && c.Before.Hand > c.Now.Hand ? Mathf.Lerp(c.Before.Hand, c.Now.Hand, s) : c.Now.Hand;

            Settle(dt);
            Roles(lone);
            bool seen = !covered && Drawn(c.Ground);
            if (!seen)
            {
                foreach (var man in c.Men) { man.Fresh = true; Place(man, dt); troopers[man.Index].Unposed = true; }
                c.Posed = false;
                (c.LastRaised, c.LastSwing) = (c.At.Raised, c.At.Swing);
                return;
            }
            Pose(dt);
        }

        // The squad's frame: place, heading and lean, how fast it walks and the phase of the stride.
        private void Settle(float dt)
        {
            var c = crew;
            var o = c.At;
            float full = Full();
            var way = Quaternion.Euler(0f, o.Yaw, 0f);
            Vector3 ahead = way * Vector3.forward, right = way * Vector3.right, at = o.At;
            float here = Level(at), back = Level(at - ahead * 2.48f);
            Vector3 middle = at - ahead * 1.2f;
            float slope = Mathf.Clamp(Mathf.Atan2(here - back, 2.48f) * Mathf.Rad2Deg, -15f, 15f);
            float roll = Mathf.Clamp(Mathf.Atan2(Level(middle + right) - Level(middle - right), 2f) * Mathf.Rad2Deg, -10f, 10f);
            bool jump = float.IsNaN(c.Height) || (Flat(at) - Flat(c.Ground)).sqrMagnitude > 9f;
            float soft = jump ? 1f : 1f - Mathf.Exp(-10f * dt);
            c.Slope = Mathf.Lerp(c.Slope, slope, soft);
            c.Roll = Mathf.Lerp(c.Roll, roll, soft);
            c.Height = Mathf.Lerp(jump ? here : c.Height, here, jump ? 1f : 1f - Mathf.Exp(-16f * dt));
            at.y = c.Height;
            // They walk when the squad moves and when it turns on the spot with the gun on their shoulders.
            float follow = 1f - Mathf.Exp(-11f * dt);
            c.Drift = jump || dt <= 0f ? Vector3.zero : Vector3.Lerp(c.Drift, Flat(anchor.position - c.LastCentre) / dt, follow);
            float speed = c.Drift.magnitude;
            c.Turned = jump ? 0f : Mathf.DeltaAngle(c.Yaw, o.Yaw);
            c.Spin = jump ? 0f : Mathf.Lerp(c.Spin, c.Turned / dt, 1f - Mathf.Exp(-20f * dt));
            float spin = Mathf.Abs(c.Spin);
            bool walking = o.Raised <= 0f && (c.Walking ? speed > .2f || spin > 5f : speed > .35f || spin > 14f);
            if (walking && !c.Walking) c.Phase = .74f;   // every man has one foot under him and the other in the air, passing it
            c.Walk = Mathf.MoveTowards(c.Walk, walking ? 1f : 0f, dt / .5f);
            bool turning = o.Raised >= full && spin > 3f;
            c.Drag = Mathf.MoveTowards(c.Drag, turning ? 1f : 0f, dt / .4f);
            (c.Ground, c.LastCentre, c.Yaw) = (at, anchor.position, o.Yaw);
            c.Turn = way * Quaternion.Euler(-c.Slope, 0f, c.Roll);

            // Every man's own way over the map: in a turn the front man goes sideways one way, the gunner the other. All keep step;
            // the pace is that of the man who has furthest to go, and sideways steps are short so that their feet do not cross.
            float pace = 1.3f;
            foreach (var man in c.Men)
            {
                if (man.Role < 0 || !troopers[man.Index].Alive) continue;
                Vector3 place = Flat(InWorld(Flat(c.Set.Men[man.Role].Walk.Hip[0]) + Tucked(man.Role)));
                Vector3 went = jump || man.Fresh || man.Transit || dt <= 0f || (place - man.Place).sqrMagnitude > 1f ? Vector3.zero : Quaternion.Inverse(way) * (place - man.Place) / dt;
                man.Place = place;
                man.Way = Vector3.Lerp(man.Way, went, follow);
                float own = Mathf.Max(man.Way.magnitude, 2.6f * Mathf.Abs(man.Way.x));
                pace = Mathf.Max(pace, man.Role == ThirdMan ? own / 1.4f : own);
            }
            c.Pace = pace = Mathf.Min(pace, 4.4f);
            foreach (var man in c.Men) man.Tread = new Vector3(Mathf.Clamp(man.Way.x / pace, -.4f, .4f), 0f, Mathf.Clamp(man.Way.z / pace, -1.2f, 1.45f));
            c.Walking = walking;
            c.LastPhase = c.Phase;
            if (walking) c.Phase += pace * dt / c.Set.Men[c.Lone ? Alone : FrontMan].Walk.Stride;
        }

        private float Full() => crew.Lone ? SetupAlone : Setup;

        // Who does what. A man who takes another's place walks there while his pose changes.
        private void Roles(bool lone)
        {
            var c = crew;
            var o = c.At;
            bool alone = lone != c.Lone && c.Posed;
            c.Lone = lone;
            if (alone) { c.AloneAt = clock; Hold(); }
            for (int i = 0; i < c.Men.Count; i++)
            {
                var man = c.Men[i];
                int role = i == o.Gunner ? lone ? Alone : Gunner : i == o.Front ? FrontMan : i == o.Third ? ThirdMan : troopers[i].Alive ? man.Role : -1;
                if (role < 0 || !troopers[i].Alive) { man.Role = -1; man.Fresh = true; continue; }
                if (role == man.Role)
                {
                    if (man.Transit && o.Hand <= 0f) (man.Transit, man.HeldAt) = (false, -100f);   // he is there
                    continue;
                }
                bool change = man.Role >= 0 && !man.Fresh;
                Log($"trooper {i} crew role {man.Role} -> {role}{(o.Hand > 0f ? " in transit" : "")}");
                man.Transit = change && o.Hand > 0f && !(role == Alone && man.Role == Gunner);
                (man.Armed, man.Stride) = (man.Role == ThirdMan, 0f);
                if (change) HoldPose(man, o.Hand > 0f ? HandTime(o.From) / 30f : .5f);
                man.Role = role;
                man.Source = -1;
            }
            bool front = o.Front < 0 && !lone, rear = false;
            if (o.Hand > 0f && c.Now.Hand > c.Before.Hand && c.Posed)
            {
                // Someone fell: the end of the gun that he carried drops until the next man has it.
                var mover = c.Men.Find(m => m.Transit);
                (front, rear) = (mover != null && mover.Role == FrontMan, mover != null && mover.Role is Gunner or Alone);
                (c.FrontMissing, c.RearMissing, c.MissingAt) = (front, rear, clock);
            }
            int box = o.Third >= 0 && o.Hand <= 0f || o.Third >= 0 && c.Box == 0 ? 0 : 1;
            if (box != c.Box)
            {
                // Without its bearer the box hangs under the gun; one that already stands on the ground stays there until they pack up.
                c.Grounded = box == 1 && c.Box == 0 && o.Raised > .97f;
                if (c.Box >= 0 && c.Posed && !c.Grounded) { c.BoxAt = clock; Hold(); }
                c.Box = box;
            }
            if (box == 0) c.Grounded = false;
            if (c.Grounded && o.Raised < .5f * Full()) { c.Grounded = false; c.BoxAt = clock; Hold(); }
        }

        private void HoldPose(Man man, float time)
        {
            Array.Copy(man.Joint, man.Held, Bones);
            (man.HeldHip, man.HeldAt, man.HeldFor) = (man.Hip, clock, time);
        }

        // The gun's pieces as they are now, to change from.
        private void Hold()
        {
            Array.Copy(crew.PieceAt, crew.HeldAt, crew.PieceAt.Length);
            Array.Copy(crew.PieceTurn, crew.HeldTurn, crew.PieceTurn.Length);
        }

        // Root of a man on the map (icons, mouse, blasts), also for one that is not drawn.
        private void Place(Man man, float dt)
        {
            var t = troopers[man.Index];
            if (!t.Alive || man.Role < 0) return;
            Vector3 spot = man.Fresh ? Spot(man) : new Vector3(man.Hip.x, 0f, man.Hip.z);
            Vector3 at = InWorld(spot);
            Vector3 moved = Flat(at - t.Position);
            if (dt > 0f) t.Velocity = moved.sqrMagnitude > 4f ? Vector3.zero : Vector3.Lerp(t.Velocity, moved / dt, 1f - Mathf.Exp(-12f * dt));
            t.Position = at;
            t.Yaw = crew.Yaw;
            t.Root.SetPositionAndRotation(at, crew.Turn);
        }

        private Vector3 Spot(Man man)
        {
            var set = crew.Set.Men[man.Role];
            Vector3 hip = crew.At.Raised <= 0f ? set.Stand.Hip[0] : crew.At.Raised >= Full() ? set.Ready.Hip[0] : Between(set.Raise, crew.At.Raised * set.Raise.Fps).Item1;
            hip.y = 0f;
            return hip + Tucked(man.Role);
        }

        private Vector3 Tucked(int role) =>
            role == ThirdMan ? new Vector3(-.72f * crew.At.Tuck * (1f - Ease(crew.At.Raised, .47f, 2f)), 0f, 0f) : Vector3.zero;

        private static (Vector3, int, int, float) Between(Motion m, float frame)
        {
            frame = m.Loop ? Mathf.Repeat(frame, m.Frames - 1) : Mathf.Clamp(frame, 0f, m.Frames - 1);
            int a = Mathf.Min((int)frame, m.Frames - 1), b = Mathf.Min(a + 1, m.Frames - 1);
            return (Vector3.Lerp(m.Hip[a], m.Hip[b], frame - a), a, b, frame - a);
        }

        private static Vector3 Take(Motion m, float frame, Quaternion[] pose)
        {
            var (hip, a, b, f) = Between(m, frame);
            for (int p = 0; p < Bones; p++) pose[p] = Quaternion.Slerp(m.Joint[a * Bones + p], m.Joint[b * Bones + p], f);
            return hip;
        }

        private static readonly Quaternion[] poseA = new Quaternion[Bones], worldTurn = new Quaternion[Bones];
        private static readonly Vector3[] worldAt = new Vector3[Bones];
        private const float Breath = 3.4f;

        // ------------------------------------------------------------------ gun

        private static float Bob(float phase, float rise) => -rise * Mathf.Cos(4f * Mathf.PI * (phase - .05f)) * .43f;   // of a carrier's hip, metres

        private (float Back, float Kick) Recoil()
        {
            float back = 0f, kick = 0f;
            for (int i = crew.Shots.Count - 1; i >= 0; i--)
            {
                float t = clock - crew.Shots[i];
                if (t > .16f || t < 0f) { if (t > 1f) { crew.Shots.RemoveAt(i); } continue; }
                float h = t < .016f ? t / .016f : Mathf.Exp(-(t - .016f) / .030f);
                back = Mathf.Max(back, h);
                kick += h * ((crew.Fired - (crew.Shots.Count - 1 - i)) % 2 == 0 ? 1f : -.35f);
            }
            return (back, kick);
        }

        private void PutPiece(string name, Vector3 at, Quaternion turn)
        {
            if (!crew.Piece.TryGetValue(name, out int i)) return;
            (crew.PieceAt[i], crew.PieceTurn[i]) = (at, turn);
        }

        private static readonly Vector3 LegWay = V(.53f, 0f, -.848f).normalized;
        private static readonly Vector3 HandleWay = V(Mathf.Sin(15f * Mathf.Deg2Rad) * Mathf.Cos(28f * Mathf.Deg2Rad), Mathf.Sin(28f * Mathf.Deg2Rad),
            -Mathf.Cos(15f * Mathf.Deg2Rad) * Mathf.Cos(28f * Mathf.Deg2Rad));

        // `senapan` of gerak.py: axis at p, yaw (left +) and pitch (up +), front legs opened by `legs`, yoke leaning, rear handles.
        private void PutGun(Vector3 p, float yaw, float pitch, float legs, float lean, float handles, float back)
        {
            Quaternion body = Rz(yaw) * Rx(pitch), yoke = Rz(yaw) * Rx(lean);
            PutPiece("mg_badan", p, body);
            Vector3 barrel = p + body * V(0f, -back, .165f);
            PutPiece("mg_laras", barrel, body);
            PutPiece("mg_dudukan", p, yoke);
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? 1f : -1f;
                string tail = side == 0 ? "_kanan" : "_kiri";
                Quaternion leg = yoke * Ry(-s * legs);
                Vector3 hinge = p + yoke * V(s * .225f, 0f, -.190f);
                PutPiece("mg_kaki" + tail, hinge, leg);
                Quaternion handle = body * Ry(-s * handles);
                hinge = p + body * V(s * .165f, -1.655f, -.020f);
                PutPiece("mg_gagang" + tail, hinge, handle);
            }
        }

        // Where the hands go: on the front legs and on the rear handles, wherever these are now.
        private void Grips()
        {
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? 1f : -1f;
                string tail = side == 0 ? "_kanan" : "_kiri";
                crew.Grip[side] = PieceOf("mg_kaki" + tail) + TurnOf("mg_kaki" + tail) * new Vector3(s * LegWay.x, LegWay.y, LegWay.z) * .428f;
                crew.Grip[2 + side] = PieceOf("mg_gagang" + tail) - TurnOf("mg_badan") * Vector3.forward * .046f
                    + TurnOf("mg_gagang" + tail) * new Vector3(s * HandleWay.x, HandleWay.y, HandleWay.z) * .335f;
            }
        }

        private Vector3 PieceOf(string name) => crew.PieceAt[crew.Piece[name]];
        private Quaternion TurnOf(string name) => crew.PieceTurn[crew.Piece[name]];

        private void PoseGun(float dt, float slopePitch)
        {
            var c = crew;
            var o = c.At;
            var (back, kick) = Recoil();
            float yaw = -o.Swing, w = Ease(c.Walk);
            if (c.Lone)
            {
                float q = Ease(o.Raised, .20f, 1.30f), lift = Bob(c.Phase, .026f) * w;
                float pitch = Mathf.Clamp(slopePitch, -10f, 6f) * (o.Raised >= SetupAlone ? 1f : 0f);
                PutGun(V(0f, 0f, 1.030f) + Rz(yaw) * V(0f, -.007f * back, 0f), yaw,
                    -21f * (1f - q) + pitch * q - lift / 1.9f * Mathf.Rad2Deg + .32f * kick, 5f, 8f, 15f, back * .055f);
            }
            else
            {
                float q = Ease(o.Raised, .95f, 1.95f);
                float pitch = o.Raised >= Setup ? Mathf.Clamp(slopePitch, -10f, 12f) : 0f;
                float z1 = Bob(c.Phase, .030f) * w, z2 = Bob(c.Phase + .56f, .030f) * w;
                float height = 2.44f * (1f - q) + (1.70f + (pitch > 0f ? .0070f : .0027f) * pitch) * q + z1;
                Vector3 p = Rz(yaw) * V(0f, -.007f * back, 0f) + V(0f, 0f, height);
                PutGun(p, yaw, pitch + .32f * kick + Mathf.Atan2(z1 - z2, 1.7f) * Mathf.Rad2Deg,
                    Mathf.Lerp(50f, 10f, q), (26f + Mathf.Min(0f, pitch + 5f)) * q, Mathf.Lerp(65f, 15f, q), back * .055f);
            }
            // The last man takes the whole weight: from two pairs of hands to one.
            float held = Ease((clock - c.AloneAt) / 1.25f);
            if (held < 1f)
                foreach (string name in GunBody) Mix(name, held);
            Grips();
            // One end without a man drops, and comes up again when the next one is there.
            float gone = clock - c.MissingAt;
            if (gone < 1.5f && (c.FrontMissing || c.RearMissing))
            {
                float dip = Ease(gone / .24f) * (1f - Ease((gone - .95f) / .5f));
                bool up = o.Raised <= .5f * Full();
                Vector3 pivot = c.FrontMissing ? (c.Grip[2] + c.Grip[3]) * .5f : PieceOf("mg_badan");
                float angle = c.FrontMissing ? up ? -24f : -20f : c.Lone ? 0f : up ? 30f : 24f;
                Quaternion turn = Quaternion.AngleAxis(-angle * dip, TurnOf("mg_badan") * Vector3.right);
                foreach (string name in GunBody)
                {
                    int i = c.Piece[name];
                    c.PieceAt[i] = pivot + turn * (c.PieceAt[i] - pivot);
                    c.PieceTurn[i] = turn * c.PieceTurn[i];
                }
                Grips();
            }
        }

        private static readonly string[] GunBody =
        {
            "mg_badan", "mg_laras", "mg_dudukan", "mg_kaki_kanan", "mg_kaki_kiri", "mg_gagang_kanan", "mg_gagang_kiri"
        };

        private void Mix(string name, float s)
        {
            int i = crew.Piece[name];
            crew.PieceAt[i] = Vector3.Lerp(crew.HeldAt[i], crew.PieceAt[i], s);
            crew.PieceTurn[i] = Quaternion.Slerp(crew.HeldTurn[i], crew.PieceTurn[i], s);
        }

        // Ammunition box, spare barrel and belt. torso = of the third man, null when there is none.
        private void PoseLoad(float dt, (Vector3 At, Quaternion Turn)? torso)
        {
            var c = crew;
            var o = c.At;
            const float width = .46f, tall = .56f, let = .97f;
            float u = o.Raised;
            Quaternion half = Rz(90f), turn;
            Vector3 at, stand = V(.86f, -1.40f, 0f);
            float ground = Level(InWorld(stand)) - InWorld(stand).y;
            if (c.Box == 1 && !c.Grounded)
            {
                // Under the gun: across it for two men, along it for the last one. It hangs, so it does not lean with the barrel.
                Quaternion body = Rz(-o.Swing);
                Vector3 axis = PieceOf("mg_badan") + TurnOf("mg_badan") * V(0f, c.Lone ? -1.05f : -1.35f, 0f);
                turn = c.Lone ? body : body * Rz(-90f);
                at = axis + V(c.Lone ? .06f : 0f, 0f, -.30f - tall);
                at.y += Mathf.Max(0f, Level(InWorld(at)) - InWorld(at).y + .03f);
            }
            else if (u < let && !c.Grounded && torso != null)
            {
                turn = torso.Value.Turn * half;
                at = torso.Value.At + torso.Value.Turn * V(0f, -.638f, -.2193f);
            }
            else
            {
                float x = Mathf.Min(1f, (u - let) / .20f), lean = c.Grounded ? 0f : 26f * (1f - x * x);
                if (u > let + .20f && !c.Grounded) { float y = (u - let - .20f) / .12f; lean = y < 1f ? 2.2f * 4f * y * (1f - y) : 0f; }
                turn = Rz(-90f) * Rx(lean) * half;
                at = V(.86f - width / 2f, -1.40f, 0f) - turn * V(-width / 2f, 0f, 0f) + Vector3.up * (ground * Ease(u, .5f, let));
            }
            PutPiece("mg_kotak", at, turn);
            float open = c.Box == 1 ? 106f : u <= 1.52f ? 0f : u < 1.68f ? 115f * Ease((u - 1.52f) / .16f)
                : 115f - 9f * Mathf.Exp(-(u - 1.68f) / .09f) * Mathf.Sin((u - 1.68f) * 34f);
            if (c.Box == 1 && !c.Grounded) open = 0f;    // shut, only the slot of the belt is open
            PutPiece("mg_tutup", at + turn * V(0f, .136f, tall + .004f), turn * Rx(open));
            float held = Ease((clock - c.BoxAt) / .8f);
            if (held < 1f) { Mix("mg_kotak", held); Mix("mg_tutup", held); }
            if (torso != null && c.Box == 0)
            {
                Vector3 clamp = V(0f, -.381f, .5954f);
                PutPiece("mg_gantungan", torso.Value.At + torso.Value.Turn * clamp, torso.Value.Turn);
                PutPiece("mg_cadangan", torso.Value.At + torso.Value.Turn * (clamp + V(-.13f, -.105f, 0f)), torso.Value.Turn * Rz(-90f));
            }
            Belt(dt);
        }

        private static readonly float[] beltTimes = { 1.66f, 1.98f, 2.11f, 2.46f, 2.68f }, beltOut = { 0f, .27f, .29f, .62f, 1f };
        private const int BeltSteps = 32;
        private static readonly Vector3[] beltAt = new Vector3[BeltSteps + 1], beltWay = new Vector3[BeltSteps + 1];
        private static readonly float[] beltLong = new float[BeltSteps + 1];
        private int shownLinks;

        // Smooth line through the keys that never leaves their values (`jalur`).
        private static float Curve(float[] at, float[] value, float x)
        {
            int last = at.Length - 1;
            if (x <= at[0]) return value[0];
            if (x >= at[last]) return value[last];
            int i = 0;
            while (i < last - 1 && at[i + 1] <= x) i++;
            float Slope(int j) => (value[j + 1] - value[j]) / (at[j + 1] - at[j]);
            float Bend(int j)
            {
                if (j == 0 || j == last) return 0f;
                float a = Slope(j - 1), b = Slope(j);
                return a * b > 0f ? 2f * a * b / (a + b) : 0f;
            }
            float h = at[i + 1] - at[i], t = (x - at[i]) / h, t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * value[i] + (t3 - 2f * t2 + t) * h * Bend(i) + (3f * t2 - 2f * t3) * value[i + 1] + (t3 - t2) * h * Bend(i + 1);
        }

        // The belt from the box into the gun; its links move one place on with every round (`jalur_sabuk`, `di_sabuk`, `mata`).
        private void Belt(float dt)
        {
            var c = crew;
            Quaternion gun = TurnOf("mg_badan"), box = TurnOf("mg_kotak");
            Vector3 a = PieceOf("mg_kotak") + box * V(0f, .2825f, .46f), d = PieceOf("mg_badan") + gun * V(.255f, -1.115f, .085f);
            Vector3 into = gun * Vector3.left;
            float gap = (d - a).magnitude;
            Vector3 b = a + V(.10f, 0f, .62f) * (gap * .80f), e = d - into * (.30f * gap) + V(.03f, 0f, .10f) * gap;
            float along = 0f;
            for (int i = 0; i <= BeltSteps; i++)
            {
                float s = i / (float)BeltSteps, r = 1f - s;
                beltAt[i] = a * (r * r * r) + b * (3f * s * r * r) + e * (3f * s * s * r) + d * (s * s * s);
                beltWay[i] = (3f * r * r * (b - a) + 6f * s * r * (e - b) + 3f * s * s * (d - e)).normalized;
                if (i > 0) along += (beltAt[i] - beltAt[i - 1]).magnitude;
                beltLong[i] = along;
            }
            bool loaded = c.Box == 1;
            c.Belt = loaded ? Mathf.MoveTowards(c.Belt, 1f, dt / .4f) : Curve(beltTimes, beltOut, c.At.Raised);
            const float link = .086f;
            float last = c.Shots.Count > 0 ? clock - c.Shots[^1] : 9f, fed = c.Fired - (1f - Mathf.Min(1f, last / .07f));
            float start = c.Belt >= 1f ? along - (1f - Mathf.Repeat(fed, 1f)) * link : along * c.Belt - link * .5f;
            int n = 0, step = BeltSteps;
            if (c.Belt > 0f)
                for (float s = start; s > 0f && n < 21; s -= link, n++)
                {
                    while (step > 1 && beltLong[step - 1] > s) step--;
                    float f = Mathf.InverseLerp(beltLong[step - 1], beltLong[step], s);
                    Vector3 way = Vector3.Slerp(beltWay[step - 1], beltWay[step], f), round = Quaternion.Slerp(box, gun, Ease(s / along)) * Vector3.forward;
                    round = (round - way * Vector3.Dot(round, way)).normalized;
                    PutPiece(LinkNames[n], Vector3.Lerp(beltAt[step - 1], beltAt[step], f), Quaternion.LookRotation(round, way));
                }
            shownLinks = n;
        }

        private static readonly string[] LinkNames = NameLinks(21);
        private static string[] NameLinks(int count)
        {
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = $"mg_mata_{i + 1:00}";
            return names;
        }

        // ------------------------------------------------------------------ men

        private void Pose(float dt)
        {
            var c = crew;
            var o = c.At;
            float full = Full(), slopePitch = TestLevel.HasValue ? 0f : o.Pitch - c.Slope;
            PoseGun(dt, slopePitch);
            (Vector3, Quaternion)? torso = null;
            var (_, kick) = Recoil();
            bool path = c.Walking || o.Raised > 0f && o.Raised < full;
            foreach (var man in c.Men)
            {
                var t = troopers[man.Index];
                if (!t.Alive || man.Role < 0) continue;
                Body(man, dt, full, slopePitch, kick);
                Feet(man, dt, path, full);
                Limbs(man, t, dt, out var chest);
                if (man.Role == ThirdMan) torso = chest;
                (man.Fresh, t.Unposed) = (false, false);
            }
            PoseLoad(dt, torso);
            Show(torso != null);
            (c.LastRaised, c.LastSwing, c.Posed) = (o.Raised, o.Swing, true);
        }

        // Hips and joints of a man in the squad's frame.
        private void Body(Man man, float dt, float full, float slopePitch, float kick)
        {
            var c = crew;
            var o = c.At;
            var set = c.Set.Men[man.Role];
            int source = o.Raised <= 0f ? 0 : o.Raised < full ? 1 : 2;
            if (source != man.Source)
            {
                if (man.Source >= 0 && !man.Fresh && !man.Transit) HoldPose(man, .25f);
                if (source == 2) c.ReadyAt = clock;
                man.Source = source;
            }
            if (man.Fresh) (man.HeldAt, man.Transit) = (-100f, false);
            var pose = man.Joint;
            Vector3 hip;
            if (source == 0)
            {
                hip = Take(set.Stand, Mathf.Repeat(clock, Breath) * set.Stand.Fps, pose);
                float w = Ease(c.Walk);
                if (w > 0f)
                {
                    Vector3 step = Take(set.Walk, Mathf.Repeat(c.Phase, 1f) * (set.Walk.Frames - 1), poseA);
                    for (int p = 0; p < Bones; p++) pose[p] = Quaternion.Slerp(pose[p], poseA[p], w);
                    hip = Vector3.Lerp(hip, step, w);
                }
            }
            else if (source == 1) hip = Take(set.Raise, o.Raised * set.Raise.Fps, pose);
            else
            {
                hip = Take(set.Ready, Mathf.Repeat(clock - c.ReadyAt, Breath) * set.Ready.Fps, pose);
                hip += Aim(man.Role, set.Aim, -o.Swing, slopePitch, pose);
                if (set.Drag != null && man.Role == ThirdMan && c.Drag > 0f)
                {
                    float w = Ease(c.Drag);
                    for (int p = 0; p < Bones; p++)
                        pose[p] *= Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(set.Ready.Joint[p]) * set.Drag.Joint[p], w);
                    hip += (set.Drag.Hip[0] - set.Ready.Hip[0]) * w;
                }
                if (man.Role is Gunner or Alone)
                {
                    // He goes round with his gun.
                    Quaternion swing = Quaternion.AngleAxis(o.Swing, Vector3.up);
                    (hip, pose[0]) = (swing * hip, swing * pose[0]);
                }
            }
            hip += Tucked(man.Role);
            if (kick != 0f)
            {
                if (man.Role == FrontMan) pose[1] *= Rx(-.25f * kick);
                else if (man.Role is Gunner or Alone) { pose[0] *= Rx(-.35f * kick); pose[1] *= Rx(.9f * kick); }
            }
            float since = clock - man.HeldAt;
            if (man.Transit || since < man.HeldFor)
            {
                if (man.Transit)
                {
                    // He gets up, goes round the side of the gun to the other's place and down into his stance there (`place` of
                    // recoil_awak.lua).
                    float t = 1f - o.Hand / HandTime(o.From), q = Mathf.Clamp01((t - .15f) / .73f), up = Ease(t, 0f, .3f), down = Ease(t, .7f, 1f);
                    q = .5f * (q + Ease(q));
                    var walk = c.Set.Men[ThirdMan].Walk;
                    Vector3 stride = Take(walk, Mathf.Repeat(man.Stride, 1f) * (walk.Frames - 1), poseA);
                    Vector3 on = Vector3.Lerp(Flat(man.HeldHip), Flat(hip), q);
                    on.x += (o.From == FrontMan ? 1.05f : man.Role is Gunner or Alone ? .35f : 0f) * Mathf.Sin(Mathf.PI * q);
                    on.y = Mathf.Lerp(Mathf.Lerp(man.HeldHip.y, stride.y, up), hip.y, down);
                    if (dt > 0f) man.Stride += Mathf.Min(Flat(on - man.Hip).magnitude, .2f) / walk.Stride;
                    hip = on;
                    for (int p = 0; p < Bones; p++) pose[p] = Quaternion.Slerp(Quaternion.Slerp(man.Held[p], poseA[p], up), pose[p], down);
                    man.Armed &= down <= 0f;
                }
                else
                {
                    float s = Ease(since / man.HeldFor);
                    hip = Vector3.Lerp(man.HeldHip, hip, s);
                    for (int p = 0; p < Bones; p++) pose[p] = Quaternion.Slerp(man.Held[p], pose[p], s);
                }
            }
            man.Hip = hip;
        }

        // What aiming does to a pose: the grid of the demo, laid over the breathing man. The gunner's has pitches only.
        private Vector3 Aim(int role, Motion grid, float yaw, float pitch, Quaternion[] pose)
        {
            if (grid == null) return Vector3.zero;
            var pitches = role == Alone ? crew.Set.PitchesAlone : crew.Set.Pitches;
            var (i, f) = Cell(pitches, pitch);
            int middle, columns = grid.Frames == 25 ? 5 : 1, j = 0;
            float g = 0f;
            if (columns > 1) (j, g) = Cell(crew.Set.Yaws, yaw);
            middle = 2 * columns + (columns > 1 ? 2 : 0);
            int a = i * columns + j, right = columns > 1 ? 1 : 0;
            Vector3 hip = Vector3.Lerp(Vector3.Lerp(grid.Hip[a], grid.Hip[a + right], g), Vector3.Lerp(grid.Hip[a + columns], grid.Hip[a + columns + right], g), f);
            for (int p = 0; p < Bones; p++)
            {
                Quaternion At(int cell) => grid.Joint[cell * Bones + p];
                Quaternion turn = Quaternion.Slerp(Quaternion.Slerp(At(a), At(a + right), g), Quaternion.Slerp(At(a + columns), At(a + columns + right), g), f);
                pose[p] *= Quaternion.Inverse(At(middle)) * turn;
            }
            return hip - grid.Hip[middle];
        }

        private static (int, float) Cell(float[] keys, float x)
        {
            int i = 0;
            while (i < keys.Length - 2 && x > keys[i + 1]) i++;
            return (i, Mathf.Clamp01((x - keys[i]) / (keys[i + 1] - keys[i])));
        }

        // ------------------------------------------------------------------ feet

        // Height of the squad's leaned plane at a point of the map.
        private float Plane(Vector3 at)
        {
            Vector3 n = crew.Turn * Vector3.up;
            return crew.Ground.y - (n.x * (at.x - crew.Ground.x) + n.z * (at.z - crew.Ground.z)) / n.y;
        }

        // A foot of the squad's frame on the map, y = height over the plane.
        private Vector3 OnMap(Vector3 ankle)
        {
            Vector3 at = InWorld(ankle);
            at.y -= Plane(at);
            return at;
        }

        private void Feet(Man man, float dt, bool path, float full)
        {
            var c = crew;
            var o = c.At;
            var set = c.Set.Men[man.Role];
            Vector3 lane = man.Transit ? Flat(man.Hip) - Flat(o.Raised <= 0f ? set.Stand.Hip[0] : o.Raised >= full ? set.Ready.Hip[0] : Between(set.Raise, o.Raised * set.Raise.Fps).Item1)
                : Tucked(man.Role);
            bool follow = path && !man.Transit, gait = c.Walking;
            var m = gait ? set.Walk : set.Raise;
            bool followed = man.OnPath && man.Path == m;
            (man.OnPath, man.Path) = (follow, m);
            if (follow)
            {
                float now = gait ? Mathf.Repeat(c.Phase, 1f) * (m.Samples - 1) : o.Raised * m.Fps;
                float before = followed ? gait ? now - (c.Phase - c.LastPhase) * (m.Samples - 1) : c.LastRaised * m.Fps : now;
                for (int side = 0; side < 2; side++) Follow(man, man.Feet[side], side, m, now, before, gait, followed, lane, dt);
                return;
            }
            // Standing: each foot keeps its place until the stance has moved away from it, then takes a step.
            var stance = o.Raised <= 0f ? set.Stand : set.Ready;
            bool turns = o.Raised >= full && man.Role is Gunner or Alone;
            float rate = c.Spin + (turns && dt > 0f ? Mathf.DeltaAngle(c.LastSwing, o.Swing) / dt : 0f);
            Quaternion swing = turns ? Quaternion.AngleAxis(o.Swing, Vector3.up) : Quaternion.identity;
            float speed = Mathf.Abs(rate) * Mathf.Deg2Rad * Flat(man.Hip).magnitude + (man.Transit ? 1.6f : 0f);
            bool calm = speed < .06f;
            float takes = Mathf.Clamp(.31f - .05f * speed, .19f, .30f);
            int worst = -1;
            float most = calm ? .015f : .12f;
            for (int side = 0; side < 2; side++)
            {
                var foot = man.Feet[side];
                Vector3 goal = OnMap(swing * stance.Ankle[side] + lane);
                Quaternion sole = c.Turn * swing * stance.Sole[side];
                if (man.Fresh)
                {
                    (foot.At, foot.Turn, foot.Flying, foot.Off, foot.OffYaw) = (goal, sole, false, Vector3.zero, 0f);
                    continue;
                }
                if (foot.Flying)
                {
                    (foot.To, foot.ToTurn) = Ahead(goal, sole, rate, Mathf.Max(0f, foot.Began + foot.Takes - clock), man);
                    Step(foot);
                    continue;
                }
                foot.Stay = false;
                if (foot.At.y > goal.y + .01f && !man.Feet[1 - side].Flying) { Lift(man, side, goal, sole, rate, .22f); continue; }   // was in the air when they stopped
                float off = Flat(goal - foot.At).magnitude + .004f * Quaternion.Angle(foot.Turn, sole);
                if (off > most) (worst, most) = (side, off);
            }
            if (worst >= 0 && !man.Fresh && !man.Feet[1 - worst].Flying && !man.Feet[worst].Flying && clock >= man.Busy)
            {
                Lift(man, worst, OnMap(swing * stance.Ankle[worst] + lane), c.Turn * swing * stance.Sole[worst], rate, takes);
                man.Busy = clock + takes - .02f;
            }
        }

        // Where the stance will be when the foot comes down.
        private (Vector3, Quaternion) Ahead(Vector3 goal, Quaternion sole, float rate, float time, Man man)
        {
            float angle = Mathf.Clamp(rate * (time + .10f), -40f, 40f);
            Quaternion turn = Quaternion.AngleAxis(angle, Vector3.up);
            Vector3 arm = goal - crew.Ground;
            Vector3 pivot = crew.At.Raised > 0f ? crew.Ground : crew.Ground - crew.Turn * new Vector3(0f, 0f, 1.435f);   // on the spot they turn about the middle of the squad
            arm = goal - pivot;
            Vector3 to = pivot + turn * new Vector3(arm.x, 0f, arm.z);
            to.y = goal.y;
            if (man.Transit) to += Flat(troopers[man.Index].Velocity) * (time + .08f);
            return (to, turn * sole);
        }

        private void Lift(Man man, int side, Vector3 goal, Quaternion sole, float rate, float takes)
        {
            var foot = man.Feet[side];
            (foot.Flying, foot.Early, foot.Began, foot.Takes, foot.From, foot.FromTurn) = (true, false, clock, takes, foot.At, foot.Turn);
            (foot.To, foot.ToTurn) = Ahead(goal, sole, rate, takes, man);
            // Not through the leg that stands: the step bends round it.
            foot.Bow = Vector3.zero;
            float most = 0f;
            Vector3 other = Flat(man.Feet[1 - side].At);
            for (int k = 1; k < 8; k++)
            {
                float u = k / 8f;
                Vector3 gap = Flat(Vector3.Lerp(foot.From, foot.To, Ease(u))) - other;
                float need = (.30f - gap.magnitude) / Mathf.Sin(Mathf.PI * u);
                if (need > most) (most, foot.Bow) = (need, gap.normalized * Mathf.Min(need, .30f));
            }
            Step(foot);
        }

        private void Step(Foot foot)
        {
            float u = Mathf.Clamp01((clock - foot.Began) / foot.Takes), s = Ease(u);
            float far = Flat(foot.To - foot.From).magnitude, rise = Mathf.Min(.13f, .03f + .17f * far) * Mathf.Pow(4f * u * (1f - u), 1.5f) * (1.18f - .36f * u);
            Vector3 at = Vector3.Lerp(foot.From, foot.To, s) + foot.Bow * Mathf.Sin(Mathf.PI * u);
            at.y = Mathf.Lerp(foot.From.y, foot.To.y, s) + rise;
            foot.At = at;
            foot.Turn = Quaternion.Slerp(foot.FromTurn, foot.ToTurn, s) * Quaternion.AngleAxis(16f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, u / .6f)) * (1f - u), Vector3.right);
            if (u < 1f) return;
            (foot.Flying, foot.At, foot.Turn, foot.Off, foot.OffYaw) = (false, foot.To, foot.ToTurn, Vector3.zero, 0f);
        }

        private static (Vector3, Quaternion) Sample(Motion m, float at, int side)
        {
            at = m.Loop ? Mathf.Repeat(at, m.Samples - 1) : Mathf.Clamp(at, 0f, m.Samples - 1);
            int a = Mathf.Min((int)at, m.Samples - 1), b = Mathf.Min(a + 1, m.Samples - 1);
            return (Vector3.Lerp(m.Ankle[a * 2 + side], m.Ankle[b * 2 + side], at - a), Quaternion.Slerp(m.Sole[a * 2 + side], m.Sole[b * 2 + side], at - a));
        }

        // What a man's own way adds to a foot of the walk, which goes straight ahead at one speed: from landing to lifting the
        // foot passes him the way he really goes. Nothing while the squad walks straight on.
        private static Vector3 Astray(Foot foot, Motion m, float at, int side)
        {
            if (m.Travel == null) return Vector3.zero;
            at = Mathf.Repeat(at, m.Samples - 1);
            int a = Mathf.Min((int)at, m.Samples - 2);
            return (foot.Tread - Vector3.forward) * Mathf.Lerp(m.Travel[a * 2 + side], m.Travel[(a + 1) * 2 + side], at - a);
        }

        private static int Nearest(Motion m, float at) =>
            m.Loop ? Mathf.RoundToInt(Mathf.Repeat(at, m.Samples - 1)) % (m.Samples - 1) : Mathf.Clamp(Mathf.RoundToInt(at), 0, m.Samples - 1);

        // A foot along a clip (walking, setting up). While it stands it moves only as the clip rolls it, whatever the squad's frame
        // does; what that leaves between it and the clip is gone by the time it comes down again.
        private void Follow(Man man, Foot foot, int side, Motion m, float now, float before, bool gait, bool followed, Vector3 lane, float dt)
        {
            var c = crew;
            int cell = Nearest(m, now), key = cell * 2 + side;
            bool down = m.Down[key], back = !gait && now < before;
            // A foot in the air holds its way the more the nearer it comes to the ground.
            float free = foot.Early ? foot.Wide / Mathf.Max(1f, foot.Takes) : down ? 1f : m.ToDown[key] / 30f;
            foot.Tread = followed && !man.Fresh ? Vector3.Lerp(foot.Tread, man.Tread, 1f - Mathf.Exp(-14f * Mathf.Clamp01(free) * dt)) : man.Tread;
            var (ankle, sole) = Sample(m, now, side);
            Vector3 at = OnMap(ankle + lane + Astray(foot, m, now, side));
            Quaternion turn = c.Turn * sole;
            if (man.Fresh)
            {
                (foot.At, foot.Turn, foot.Off, foot.OffYaw, foot.Flying, foot.Early) = (at, turn, Vector3.zero, 0f, false, false);
                return;
            }
            // From standing, or from a step begun there: what is between the foot and the clip closes during the next swing.
            int ring = m.Samples - 1;
            var mate = man.Feet[1 - side];
            void Leave(int until)
            {
                until = Mathf.Max(gait ? 14 : 8, until);
                (foot.Early, foot.Stay, foot.Takes, foot.Wide, foot.From, foot.FromTurn) = (true, false, until, until, foot.At, foot.Turn);
            }
            if (!followed)
            {
                // In the air or on its toes, from a step or another clip: it comes down where this one wants it.
                bool swinging = foot.Flying || foot.Early || foot.At.y > .33f || down && Vector3.Angle(foot.Turn * Vector3.up, turn * Vector3.up) > 5f;
                (foot.Flying, foot.Early, foot.Off, foot.OffYaw) = (false, false, foot.At - at, Mathf.DeltaAngle(turn.eulerAngles.y, foot.Turn.eulerAngles.y));
                foot.Stay = gait && !down && !swinging;
                if (swinging) Leave(m.ToDown[key]);
            }
            float cells = Mathf.Abs(now - before);
            bool stands = !mate.Early && !mate.Flying && !mate.Stay && m.Down[cell * 2 + 1 - side];
            if (foot.Stay)
            {
                if (!down && !stands) { foot.Off = foot.At - at; return; }
                foot.Stay = false;
                if (!down) Leave(m.ToDown[key]);
            }
            if (foot.Early)
            {
                // Left behind before its time (the first strides): it swings straight to where the clip puts it down next.
                if (down && foot.Wide <= 0f) (foot.Early, foot.Off, foot.OffYaw) = (false, foot.At - at, 0f);
                else
                {
                    foot.Wide -= cells;
                    float left = Mathf.Max(0f, foot.Wide), u = 1f - left / Mathf.Max(1f, foot.Takes), then = back ? now - left : now + left;
                    var (land, flat) = Sample(m, then, side);
                    Vector3 to = OnMap(land + lane + Astray(foot, m, then, side)) + c.Turn * foot.Tread * (left / (m.Samples - 1) * m.Stride);
                    to.y = land.y;
                    float s = Ease(u);
                    Vector3 on = Vector3.Lerp(foot.From, to, s);
                    on.y = Mathf.Lerp(foot.From.y, to.y, s) + .11f * Mathf.Pow(4f * u * (1f - u), 1.5f);
                    (foot.At, foot.Turn) = (on, Quaternion.Slerp(foot.FromTurn, c.Turn * flat, s));
                    return;
                }
            }
            if (down)
            {
                bool stood = followed && m.Down[Nearest(m, before) * 2 + side];
                Vector3 gap = foot.Off;
                if (stood)
                {
                    var (was, _) = Sample(m, before, side);
                    gap = foot.At + c.Turn * (ankle - was + (gait ? Vector3.forward * ((now - before) / (m.Samples - 1) * m.Stride) : Vector3.zero)) - at;
                    foot.OffYaw -= c.Turned;
                }
                foot.Off = new Vector3(gap.x, foot.Off.y * Mathf.Exp(-18f * dt), gap.z);
                foot.At = at + foot.Off;
                foot.Turn = Quaternion.AngleAxis(foot.OffYaw, Vector3.up) * turn;
                // Out of the leg's reach, or left behind when the squad brakes or turns.
                Vector3 reach = Quaternion.Euler(0f, -c.Yaw, 0f) * Flat(foot.At - InWorld(man.Hip)) - Vector3.right * (side == 0 ? .35f : -.35f);
                float away = Flat(foot.Off).sqrMagnitude;
                if (gait && away > .0025f && (stands && (away > .13f || reach.z < -.56f || reach.sqrMagnitude > .52f) || reach.z < -.70f || reach.sqrMagnitude > .75f))
                {
                    int until = 0;
                    while (until < ring && m.Down[(cell + until) % ring * 2 + side]) until++;
                    Leave(until + m.ToDown[(cell + until) % ring * 2 + side]);
                }
                return;
            }
            float ahead = back ? m.SinceDown[key] : m.ToDown[key], keep = ahead <= 0f ? 0f : Mathf.Clamp01((ahead - cells) / ahead);
            if (cells <= 0f) keep = 1f;
            foot.Off *= keep;
            foot.OffYaw *= keep;
            foot.At = at + foot.Off;
            foot.Turn = Quaternion.AngleAxis(foot.OffYaw, Vector3.up) * turn;
        }

        // ------------------------------------------------------------------ limbs and output

        // Legs reach for the feet, hands for the grips; then the pieces are set.
        private void Limbs(Man man, Trooper t, float dt, out (Vector3, Quaternion) chest)
        {
            var c = crew;
            var set = c.Set;
            var pose = man.Joint;
            Quaternion inverse = Quaternion.Inverse(c.Turn);
            Vector3 hip = man.Hip;
            float knees = man.Role == FrontMan ? Mathf.Lerp(8f, 11f, Ease(c.At.Raised, .95f, 1.95f)) : man.Role == Alone ? Mathf.Lerp(6f, 11f, Ease(c.At.Raised, .2f, 1.3f)) : 8f;
            Vector3 Ankle(int side)
            {
                Vector3 at = man.Feet[side].At;
                at.y += Level(at);
                return inverse * (at - c.Ground);
            }
            Vector3 right = Ankle(0), left = Ankle(1);
            for (int round = 0; round < 3; round++)
            {
                float over = Mathf.Max(LegOver(hip, pose[0], 12, right), LegOver(hip, pose[0], 15, left));
                if (over < 1e-4f) break;
                hip.y -= Mathf.Min(.10f, over * 1.15f + 1e-4f);
            }
            worldTurn[0] = pose[0];
            worldAt[0] = hip;
            Leg(12, right, inverse * man.Feet[0].Turn, knees, 1f);
            Leg(15, left, inverse * man.Feet[1].Turn, knees, -1f);
            for (int p = 1; p < 12; p++)
            {
                int parent = set.Parents[p];
                worldTurn[p] = worldTurn[parent] * pose[p];
                worldAt[p] = worldAt[parent] + worldTurn[parent] * set.Seat[p];
            }
            float grip = man.Transit ? Ease(1f - c.At.Hand / HandTime(c.At.From), .7f, 1f) : 1f;   // carriers never let go of the gun
            if (man.Role != ThirdMan && grip > 0f)
            {
                int first = man.Role == FrontMan ? 0 : 2;
                Hand(4, c.Grip[first], V(-.010f, 0f, -.207f), grip);
                Hand(9, c.Grip[first + 1], V(.038f, 0f, -.192f), grip);
            }
            chest = (worldAt[1], worldTurn[1]);
            Vector3 root = new(man.Hip.x, 0f, man.Hip.z);
            Place(man, dt);
            for (int p = 0; p < Bones; p++)
                if (t.Parts[p] != null) t.Parts[p].SetLocalPositionAndRotation(worldAt[p] - root, worldTurn[p] * set.Unpack[p]);
            // The carriers leave their rifles: the gun takes both hands.
            if (t.Parts[7] != null) t.Parts[7].localScale = man.Role == ThirdMan || man.Transit && man.Armed ? Vector3.one : Vector3.zero;
        }

        private const float LegMost = .84795f;   // thigh and shin with the knee bent 7 degrees

        private float LegOver(Vector3 hip, Quaternion pelvis, int thigh, Vector3 ankle) =>
            Mathf.Max(0f, (ankle - hip - pelvis * crew.Set.Seat[thigh]).magnitude - LegMost);

        // `ik_kaki`: the knee points ahead of the foot, opened outwards.
        private void Leg(int thigh, Vector3 ankle, Quaternion sole, float knees, float s)
        {
            Vector3 socket = worldAt[0] + worldTurn[0] * crew.Set.Seat[thigh], d = ankle - socket;
            float length = Mathf.Min(d.magnitude, LegMost);
            Vector3 up = -d.normalized, ahead = Flat(sole * Vector3.forward);
            if (ahead.sqrMagnitude < 1e-4f) ahead = Flat(worldTurn[0] * Vector3.forward);
            ahead = Quaternion.AngleAxis(s * knees, Vector3.up) * ahead.normalized;
            ahead = (ahead - up * Vector3.Dot(ahead, up)).normalized;
            Quaternion straight = Quaternion.LookRotation(ahead, up);
            float knee = 180f - Mathf.Acos(Mathf.Clamp((Thigh * Thigh + Shin * Shin - length * length) / (2f * Thigh * Shin), -1f, 1f)) * Mathf.Rad2Deg;
            float lift = Mathf.Acos(Mathf.Clamp((Thigh * Thigh + length * length - Shin * Shin) / (2f * Thigh * length), -1f, 1f)) * Mathf.Rad2Deg;
            worldTurn[thigh] = straight * Rx(lift);
            worldAt[thigh] = socket;
            worldTurn[thigh + 1] = worldTurn[thigh] * Rx(-knee);
            worldAt[thigh + 1] = socket + worldTurn[thigh] * (Vector3.down * Thigh);
            worldTurn[thigh + 2] = sole;
            worldAt[thigh + 2] = worldAt[thigh + 1] + worldTurn[thigh + 1] * (Vector3.down * Shin);
        }

        // The clip's arm, moved so that the palm is on the grip: a few millimetres in the poses of the demo, more on uneven ground.
        private void Hand(int arm, Vector3 grip, Vector3 palm, float weight)
        {
            int elbow = arm + 1, wrist = arm + 2;
            Vector3 shoulder = worldAt[arm], from = worldAt[wrist];
            Vector3 to = Vector3.Lerp(from, grip - worldTurn[wrist] * palm, weight), reach = to - shoulder;
            Vector3 a = worldAt[elbow] - shoulder, b = from - worldAt[elbow];
            float la = a.magnitude, lb = b.magnitude, d = Mathf.Clamp(reach.magnitude, Mathf.Abs(la - lb) + .01f, la + lb - .002f);
            Vector3 way = reach.normalized, out1 = a - way * Vector3.Dot(a, way);
            if (out1.sqrMagnitude < 1e-6f) return;
            float along = (la * la + d * d - lb * lb) / (2f * d);
            Vector3 joint = shoulder + way * along + out1.normalized * Mathf.Sqrt(Mathf.Max(0f, la * la - along * along));
            Vector3 end = shoulder + way * d;
            Quaternion upper = Quaternion.FromToRotation(a, joint - shoulder), lower = Quaternion.FromToRotation(upper * b, end - joint) * upper;
            Quaternion hand = worldTurn[wrist];
            worldTurn[arm] = upper * worldTurn[arm];
            worldTurn[elbow] = lower * worldTurn[elbow];
            worldAt[elbow] = joint;
            worldAt[wrist] = end;
            worldTurn[wrist] = hand;
            if (weight >= 1f) crew.Miss = Mathf.Max(crew.Miss, (end + hand * palm - grip).magnitude);
            if (arm == 4) worldAt[7] = end + hand * crew.Set.Seat[7];
        }

        private void Show(bool bearer)
        {
            var c = crew;
            var gun = c.Gun;
            gun.Root.SetPositionAndRotation(c.Ground, c.Turn);
            gun.Position = c.Ground;
            for (int i = 0; i < gun.Parts.Length; i++)
            {
                string name = gun.K.Set.Pieces[i];
                bool on = name.StartsWith("mg_mata_", StringComparison.Ordinal) ? int.Parse(name.AsSpan(8)) <= shownLinks
                    : name is not ("mg_gantungan" or "mg_cadangan") || bearer && c.Box == 0;
                gun.Parts[i].localScale = on ? Vector3.one : Vector3.zero;
                if (on) gun.Parts[i].SetLocalPositionAndRotation(c.PieceAt[i], c.PieceTurn[i]);
            }
            Quaternion barrel = TurnOf("mg_laras");
            c.Muzzle = InWorld(PieceOf("mg_laras") + barrel * V(0f, 1.02f, 0f));
            c.MuzzleWay = c.Turn * barrel * Vector3.forward;
        }

        /// <summary>The gun fired a round: where from, and whose hands it is in.</summary>
        private bool CrewShot(Vector3 source, out Vector3 muzzle, out int trooperIndex)
        {
            var c = crew;
            (muzzle, trooperIndex) = (default, -1);
            if (!c.Known || c.Now.Gunner < 0 || c.Now.Gunner >= troopers.Count || !troopers[c.Now.Gunner].Alive) return false;
            c.Fired++;
            c.Shots.Add(clock);
            trooperIndex = c.Now.Gunner;
            troopers[trooperIndex].Shots++;
            muzzle = c.Posed ? c.Muzzle : source;   // out of view: Recoil's own muzzle is within a few centimetres
            return true;
        }

        // The unit is gone: with its last man the gun blows up; while Recoil has not said so, it stays as it was.
        private bool OrphanedGun(float dt)
        {
            foreach (var t in troopers) if (t.Alive) return true;
            GunGone(dt);
            bool there = clock - crew.GoneAt <= CorpseTime + SinkTime;
            crew.Gun.Root.gameObject.SetActive(there && crew.Known);
            return there;
        }

        // The last man is dead: the gun and its ammunition go up after him.
        private void GunGone(float dt)
        {
            var c = crew;
            if (c.GoneAt < 0f)
            {
                c.GoneAt = clock;
                c.Gun.Shards = null;
                c.Gun.BlastAt = clock + .16f;
                c.Gun.DiedAt = clock;
            }
            float age = clock - c.GoneAt;
            if (c.Gun.Shards == null && clock >= c.Gun.BlastAt)
            {
                c.Gun.Position = InWorld(V(.2f, -1.1f, 0f));
                c.Gun.Velocity = Vector3.zero;
                if (c.Posed) Burst(c.Gun);
                else c.GoneAt = clock - CorpseTime - SinkTime - 1f;   // never drawn: nothing to scatter
            }
            if (c.Gun.Shards != null) Fly(c.Gun, dt, age > CorpseTime ? (age - CorpseTime) / SinkTime * 1.2f : 0f);
        }
    }
}
