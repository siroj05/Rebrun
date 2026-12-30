using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    internal sealed class TrackedVehicleMotion : MonoBehaviour
    {
        internal sealed class Track
        {
            internal (string Name, float Radius)[] Wheels;
            internal string[] Phases;
            internal float Pitch, HalfGauge;
            internal bool Grounded;     // the hull rocks above its tracks and wheels (Heavy Tank F2, as in its Blender demo)
        }

        internal sealed class Rig
        {
            internal readonly List<Track> Tracks = new();
            internal readonly List<Tire> Tires = new();
            internal string[] ChassisParts;
            internal string Barrel;    // one piece, or several "a,b" kicked one at a time by the firing muzzle
            internal float RecoilDistance, RecoilAttack, RecoilReturn;
            // Parts that keep turning on a carrier (radar dish on the turret), degrees per second. First part = pivot.
            internal string SpinCarrier;
            internal string[] SpinParts;
            internal float SpinSpeed;
            // Construction arms (Engineer F2): turntable, hinge, head, barrel, tip per arm; see BuilderArms.
            internal string[][] Arms;
            internal float ArmAngle;
            internal Vector2 CabEdge;
            internal Vector3 CabRoof;   // inner side x, roof y, front z
        }

        internal readonly struct Tire
        {
            internal readonly string Name, Steering;
            // Clearance: metres between the tire and the wheel arch above it, for a rig whose wheels stay on the ground while
            // the hull rocks on them (Raider Car, as in its Blender demo). 0: the wheels rock with the hull.
            internal readonly float Radius, Limit, X, Clearance;
            internal Tire(string name, string steering, float radius, float limit, float x = 0f, float clearance = 0f) =>
                (Name, Steering, Radius, Limit, X, Clearance) = (name, steering, radius, limit, x, clearance);
        }

        internal const float MaxPitch = 2.5f, MaxRoll = 3.0f, LevelReturn = 9f;
        internal const float ShotPitch = .65f, SampleRate = 30f;

        private sealed class Side
        {
            private readonly (Transform Transform, Quaternion RestRotation, float Radius)[] wheels;
            private readonly Transform[] phases;
            private readonly float pitch;
            private double distance;
            private int visiblePhase = -1;
            internal readonly float GaugeOffset;

            internal Side(Track rig, IReadOnlyDictionary<string, Transform> parts, Transform chassis)
            {
                pitch = rig.Pitch;
                // Some wheels are modeled at a centered X pivot with the mesh
                // offset sideways. Read the belt's physical side from its geometry.
                var belt = parts[rig.Phases[0]];
                float beltCenterX = belt.localPosition.x + belt.GetComponent<MeshFilter>().sharedMesh.bounds.center.x;
                GaugeOffset = Mathf.Sign(beltCenterX) * rig.HalfGauge;
                wheels = new (Transform, Quaternion, float)[rig.Wheels.Length];
                phases = new Transform[rig.Phases.Length];
                for (int i = 0; i < wheels.Length; i++)
                {
                    var wheel = parts[rig.Wheels[i].Name];
                    wheel.SetParent(chassis, false);
                    wheels[i] = (wheel, wheel.localRotation, rig.Wheels[i].Radius);
                }
                for (int i = 0; i < phases.Length; i++)
                {
                    phases[i] = parts[rig.Phases[i]];
                    phases[i].SetParent(chassis, false);
                }
            }

            internal void Reset()
            {
                distance = 0;
                for (int i = 0; i < phases.Length; i++)
                    phases[i].gameObject.SetActive(i == 0);
                visiblePhase = 0;
                foreach (var wheel in wheels) wheel.Transform.localRotation = wheel.RestRotation;
            }

            private bool stale;   // turned out of view: wheels and belt still show an older distance

            internal void Advance(float travel, float turn, bool draw)
            {
                travel -= turn * GaugeOffset;
                bool moved = Mathf.Abs(travel) >= .000001f;
                if (moved) distance += travel;
                if (!draw) { stale |= moved; return; }
                if (!moved && !stale) return;
                stale = false;
                foreach (var wheel in wheels)
                {
                    float degrees = (float)((distance / wheel.Radius * Mathf.Rad2Deg) % 360);
                    wheel.Transform.localRotation = wheel.RestRotation * Quaternion.AngleAxis(degrees, Vector3.right);
                }
                double cycle = distance / pitch;
                int next = Mathf.Min(phases.Length - 1, (int)((cycle - System.Math.Floor(cycle)) * phases.Length));
                if (next == visiblePhase) return;
                if (visiblePhase >= 0) phases[visiblePhase].gameObject.SetActive(false);
                phases[next].gameObject.SetActive(true);
                visiblePhase = next;
            }
        }

        private sealed class SteeredWheel
        {
            private readonly Transform wheel, steering;
            private readonly Vector3 rest, pivot;
            private readonly Quaternion wheelRotation, steeringRotation;
            private readonly float radius, limit, clearance;
            private float yaw;
            private double distance;

            internal SteeredWheel(Tire tire, IReadOnlyDictionary<string, Transform> parts, Transform chassis)
            {
                wheel = parts[tire.Name];
                wheel.SetParent(chassis, false);
                rest = wheel.localPosition;
                wheelRotation = wheel.localRotation;
                radius = tire.Radius;
                limit = tire.Limit;
                clearance = tire.Clearance;
                steering = tire.Steering.Length > 0 ? parts[tire.Steering] : null;
                if (steering == null) return;
                steering.SetParent(chassis, false);
                pivot = steering.localPosition;
                steeringRotation = steering.localRotation;
            }

            internal void Reset()
            {
                distance = yaw = 0;
                wheel.SetLocalPositionAndRotation(rest, wheelRotation);
                if (steering != null) steering.localRotation = steeringRotation;
            }

            // Metres the hull would sink into this tire at this tilt.
            internal float Sunk(Quaternion tilt)
            {
                if (clearance <= 0f) return 0f;
                var arch = rest + Vector3.up * radius;
                return arch.y - (tilt * arch).y - clearance;
            }

            internal void Advance(float travel, float turn, float deltaTime, bool draw)
            {
                float forward = travel - turn * rest.x;
                float sideways = turn * rest.z;
                float targetYaw = Mathf.Abs(forward) > .0001f
                    ? Mathf.Clamp(Mathf.Atan(sideways / forward) * Mathf.Rad2Deg, -limit, limit) : 0f;
                yaw = Mathf.MoveTowards(yaw, targetYaw, 150f * deltaTime);
                distance += forward;
                if (!draw) return;
                var steer = Quaternion.AngleAxis(yaw, Vector3.up);
                var spin = Quaternion.AngleAxis((float)(distance / radius * Mathf.Rad2Deg % 360), Vector3.right);
                wheel.SetLocalPositionAndRotation(steering == null ? rest : pivot + steer * (rest - pivot),
                    steer * wheelRotation * spin);
                if (steering != null) steering.localRotation = steer * steeringRotation;
            }
        }

        private readonly List<Side> tracks = new();
        private readonly List<SteeredWheel> tires = new();
        private readonly HashSet<Transform> driveParts = new();
        private Transform chassis;
        private Vector3 previousPosition;
        // Barrels that kick back: one per muzzle (moncong, moncong_2, ...) when the rig names several (Heavy Tank F1
        // twin gun, user 2026-12-18: "hentakan larasnya sesuai laras yang nembak"), else one for every shot.
        private sealed class Kick { internal Transform Part, Parent; internal Vector3 Rest; internal int LastShot = -1; }
        private readonly List<Kick> kicks = new();
        private float previousYaw, speed, pitch, roll;
        private float attack, recover, recoilDistance;
        private int lastShot = -1;
        private bool localMotion;
        private Transform spinCarrier;
        private (Transform Part, Vector3 Offset)[] spinParts;   // Offset: first part from the carrier, others from the first
        private float spinSpeed, spinAngle;

        internal void Configure(Rig rig, IReadOnlyDictionary<string, Transform> parts,
            IReadOnlyDictionary<string, WalkerMotion.Binding> bind, bool useUnity)
        {
            chassis = new GameObject("Visual chassis").transform;
            chassis.SetParent(transform, false);
            // Rigs name the hull "badan"; flat models (Medium Tank F1) have none, so every part that is not a
            // wheel, belt phase or tire rides the chassis instead.
            var hull = rig.ChassisParts.Where(parts.ContainsKey).ToList();
            if (hull.Count == 0)
            {
                var drive = new HashSet<string>();
                foreach (var track in rig.Tracks) { drive.UnionWith(track.Phases); drive.UnionWith(track.Wheels.Select(w => w.Item1)); }
                foreach (var tire in rig.Tires) { drive.Add(tire.Name); drive.Add(tire.Steering); }
                hull = parts.Keys.Where(name => !drive.Contains(name)).ToList();
            }
            foreach (string name in hull) parts[name].SetParent(chassis, false);
            foreach (var track in rig.Tracks)
            {
                tracks.Add(new Side(track, parts, track.Grounded ? transform : chassis));
                foreach (var wheel in track.Wheels) driveParts.Add(parts[wheel.Name]);
                foreach (var phase in track.Phases) driveParts.Add(parts[phase]);
            }
            foreach (var tire in rig.Tires)
            {
                tires.Add(new SteeredWheel(tire, parts, tire.Clearance > 0f ? transform : chassis));
                driveParts.Add(parts[tire.Name]);
                if (tire.Steering.Length > 0) driveParts.Add(parts[tire.Steering]);
            }
            if (rig.Barrel != null)
                foreach (string name in rig.Barrel.Split(','))
                {
                    var binding = bind[name];
                    kicks.Add(new Kick { Part = parts[name], Rest = binding.RestOffset,
                                         Parent = binding.Parent == null ? null : parts[binding.Parent] });
                }
            (attack, recover, recoilDistance) = (rig.RecoilAttack, rig.RecoilReturn, rig.RecoilDistance);
            if (rig.SpinParts != null)
            {
                spinCarrier = parts[rig.SpinCarrier];
                spinSpeed = rig.SpinSpeed;
                Vector3 pivot = parts[rig.SpinParts[0]].localPosition;
                spinParts = rig.SpinParts.Select((name, i) =>
                    (parts[name], parts[name].localPosition - (i == 0 ? spinCarrier.localPosition : pivot))).ToArray();
            }
            if (rig.Arms != null) gameObject.AddComponent<BuilderArms>().Configure(rig, parts, chassis);
            SetMode(useUnity);
        }

        internal IEnumerable<Transform> DriveParts => driveParts;
        internal Transform RecoilPart => kicks.Count > 0 ? kicks[0].Part : null;

        internal void SetMode(bool useUnity)
        {
            localMotion = useUnity;
            previousPosition = transform.position;
            previousYaw = transform.eulerAngles.y;
            speed = pitch = roll = 0f;
            lastShot = -1;
            foreach (var kick in kicks) kick.LastShot = -1;
            chassis.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (!useUnity) return;
            foreach (var track in tracks) track.Reset();
            foreach (var tire in tires) tire.Reset();
        }

        // muzzle: 1 = moncong, 2 = moncong_2, ... (0 = unknown: every barrel).
        internal void Fire(int frame, int muzzle = 0)
        {
            if (!localMotion || kicks.Count == 0) return;   // no barrel that slides back (Raider Car): the hull does not nod either
            lastShot = Mathf.Max(lastShot, frame);
            for (int i = 0; i < kicks.Count; i++)
                if (kicks.Count == 1 || muzzle <= 0 || muzzle == i + 1)
                    kicks[i].LastShot = Mathf.Max(kicks[i].LastShot, frame);
        }

        // draw false (out of view): distance and speed go on, no piece is moved.
        internal void Present(float deltaTime, float renderFrame, bool draw = true)
        {
            if (!localMotion) return;
            float yaw = transform.eulerAngles.y;
            float turnDegrees = Mathf.DeltaAngle(previousYaw, yaw);
            float turn = turnDegrees * Mathf.Deg2Rad;
            var forward = Quaternion.Euler(0f, previousYaw + turnDegrees * .5f, 0f) * Vector3.forward;
            float travel = Vector3.Dot(transform.position - previousPosition, forward);
            previousPosition = transform.position;
            previousYaw = yaw;
            foreach (var track in tracks) track.Advance(travel, turn, draw);
            foreach (var tire in tires) tire.Advance(travel, turn, deltaTime, draw);

            if (deltaTime > .0001f)
            {
                float follow = 1f - Mathf.Exp(-LevelReturn * deltaTime);
                float previousSpeed = speed;
                speed = Mathf.Lerp(speed, travel / deltaTime, follow);
                float acceleration = (speed - previousSpeed) / deltaTime;
                float targetPitch = Mathf.Clamp(-acceleration * .28f, -MaxPitch, MaxPitch);
                float targetRoll = Mathf.Clamp(turn / deltaTime * Mathf.Abs(speed) * .46f, -MaxRoll, MaxRoll);
                pitch = Mathf.Lerp(pitch, targetPitch, follow);
                roll = Mathf.Lerp(roll, targetRoll, follow);
            }
            spinAngle = Mathf.Repeat(spinAngle + spinSpeed * deltaTime, 360f);
            if (!draw) return;
            if (spinParts != null)
            {
                Vector3 pivot = spinCarrier.localPosition + spinCarrier.localRotation * spinParts[0].Offset;
                var turned = spinCarrier.localRotation * Quaternion.AngleAxis(spinAngle, Vector3.up);
                for (int i = 0; i < spinParts.Length; i++)
                    spinParts[i].Part.SetLocalPositionAndRotation(i == 0 ? pivot : pivot + turned * spinParts[i].Offset, turned);
            }
            float recoil = RecoilAt(renderFrame, lastShot);
            var tilt = Quaternion.Euler(pitch - ShotPitch * recoil, 0f, roll);
            // Tight wheel arches: the hull leans on the lower wheels and its other side comes up.
            float lift = 0f;
            foreach (var tire in tires) lift = Mathf.Max(lift, tire.Sunk(tilt));
            chassis.SetLocalPositionAndRotation(Vector3.up * lift, tilt);
            foreach (var kick in kicks)
            {
                // The rest socket still follows the native turret and elevation. Use the
                // model-space bind of its carrier to avoid applying its native kick twice.
                Vector3 socket = kick.Parent == null ? kick.Rest
                    : kick.Parent.localPosition + kick.Parent.localRotation * kick.Rest;
                kick.Part.localPosition = socket - kick.Part.localRotation * Vector3.forward
                    * (recoilDistance * RecoilAt(renderFrame, kick.LastShot));
            }
        }

        private float RecoilAt(float renderFrame, int shot)
        {
            if (shot < 0) return 0;
            float elapsed = (renderFrame - shot) / SampleRate;
            if (elapsed < 0) return 0;
            return elapsed < attack
                ? Mathf.SmoothStep(0f, 1f, elapsed / attack)
                : Mathf.SmoothStep(1f, 0f, (elapsed - attack) / recover);
        }
    }
}
