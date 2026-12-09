using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Procedural walk for every two-legged robot, the same rule as Tools/demo_gerak_robot.py (Blender demo).
    /// Legs are found from piece names (paha / betis / telapak, kiri / kanan, optional poros_ pivots); feet stay
    /// planted in the world and step when the body leaves them behind, so walking, turning, turning in place,
    /// stopping and slopes all come from one rule. Two-bone IK keeps the model's own knee bend (a straight leg
    /// with the foot welded to the shin bends backward). The pelvis has weight (bob, sway, roll, twist, lean,
    /// landing dip), the upper body and weapons lag on springs on top of Recoil's aim pose, and pistons keep
    /// aiming at each other. Unity owns the leg pieces; every other piece keeps Recoil's pose plus the offset.
    /// </summary>
    internal sealed class RobotGait : MonoBehaviour
    {
        private const float Tick = 1f / 120f, ReferenceLeg = .925f;

        private sealed class Piece
        {
            internal Transform Part;
            internal string Name, Role, Side;
            internal Vector3 RestPosition;
            internal Quaternion RestRotation;
        }

        private sealed class Leg
        {
            internal float Sign, Upper, Lower;
            internal Vector3 Hip, Knee, Ankle, Sole, End, Bend;
            internal bool HasAnkle;
            internal readonly List<Piece> Thigh = new(), Shin = new(), Foot = new();
            internal readonly List<(Piece Housing, Piece Rod)> Pistons = new();
            // Planner, world space.
            internal Vector3 Plant, From, To, Position;
            internal float PlantYaw, FromYaw, ToYaw, Yaw, Pitch, S, Duration;
            internal bool Swing;
        }

        private struct Spring
        {
            internal float K, C, X, V;
            internal Spring(float k, float damping) { K = k; C = 2f * Mathf.Sqrt(k) * damping; X = V = 0f; }
            internal float Acceleration(float target) => K * (target - X) - C * V;
            internal void Step(float target, float force = 0f)
            {
                V += (Acceleration(target) + force) * Tick;
                X += V * Tick;
            }
        }

        private readonly List<Piece> pieces = new();
        private readonly Leg[] legs = new Leg[2];
        private readonly Dictionary<string, Vector3> armPivots = new();
        private readonly HashSet<Transform> owned = new();
        private Func<Transform, bool> hasRecoilPose;
        private Func<Vector3, float> ground;
        private float legLength, hipHeight, soleHeight, metres, maxSpeed, footWidth;
        private Spring bob = new(260f, .55f), lateral = new(120f, .8f), roll = new(150f, .7f), twist = new(150f, .7f),
            pitch = new(90f, .8f), upperPitch = new(140f, .35f), upperRoll = new(140f, .4f), armPitch = new(70f, .25f),
            baseline = new(60f, 1f);
        private bool active, started;
        private float runFraction, accumulator, clock, stopped, yawRate, speed, accel, lastYaw;
        private Vector3 velocity, lastPosition;

        /// <summary>World positions of feet that just landed (consumed by the track marks).</summary>
        internal readonly List<(Vector3 Position, float Yaw, float Width, float Length)> Landings = new();
        internal IEnumerable<Transform> DriveParts => owned;
        internal bool Owns(Transform part) => active && owned.Contains(part);
        internal string Describe()
        {
            var l = legs[0];
            return $"L {legLength:0.00} hipY {hipHeight:0.00} soleY {soleHeight:0.00} scale {transform.lossyScale} rot {transform.rotation.eulerAngles} "
                + $"bob {bob.X:0.00} base {baseline.X:0.00} lat {lateral.X:0.00} pitch {pitch.X:0.00} active {active} started {started} "
                + $"foot0 {transform.InverseTransformPoint(legs[0].Position)} foot1 {transform.InverseTransformPoint(legs[1].Position)} "
                + $"thighPos {legs[0].Thigh[0].Part.localPosition} restThigh {legs[0].Thigh[0].RestPosition} speed {speed:0.00}";
        }

        private static string RoleOf(string name)
        {
            if (name.Contains("piston")) return name.Contains("housing") ? "piston_h" : "piston_b";
            if (name.Contains("paha")) return name.StartsWith("poros") ? "hip" : "thigh";
            if (name.Contains("lutut")) return "knee";
            if (name.Contains("betis")) return "shin";
            if (name.Contains("telapak")) return name.StartsWith("poros") ? "ankle" : "foot";
            if (name is "akar" or "gerak_pinggul" or "pinggul") return "pelvis";
            if (name.Contains("lengan") || name.Contains("laras") || name.Contains("hentak") || name.Contains("moncong")) return "arm";
            return "upper";
        }

        private static string SideOf(string name) => name.Contains("kiri") ? "kiri" : name.Contains("kanan") ? "kanan" : "";

        /// <summary>Find two legs in the model; false (and nothing changes) when the model is not a two-legged robot.</summary>
        internal bool Configure(IReadOnlyDictionary<string, Transform> parts, float speed, Func<Vector3, float> surface,
            Func<Transform, bool> recoilPose, bool useUnity)
        {
            foreach (var pair in parts)
                pieces.Add(new Piece
                {
                    Part = pair.Value, Name = pair.Key, Role = RoleOf(pair.Key), Side = SideOf(pair.Key),
                    RestPosition = pair.Value.localPosition, RestRotation = pair.Value.localRotation
                });
            int found = 0;
            foreach (var side in new[] { "kiri", "kanan" })
            {
                List<Piece> Of(string role) => pieces.FindAll(p => p.Side == side && p.Role == role);
                var thigh = Of("thigh");
                var shin = Of("shin");
                if (thigh.Count == 0 || shin.Count == 0 || found == 2) continue;
                var hip = Of("hip");
                var knee = Of("knee");
                var ankle = Of("ankle");
                var foot = Of("foot");
                var leg = new Leg
                {
                    Hip = (hip.Count > 0 ? hip[0] : thigh[0]).RestPosition,
                    Knee = (knee.Count > 0 ? knee[0] : shin[0]).RestPosition,
                    HasAnkle = ankle.Count > 0 || foot.Count > 0
                };
                if (leg.HasAnkle) leg.Ankle = (ankle.Count > 0 ? ankle[0] : foot[0]).RestPosition;
                if (!Sole(foot.Count > 0 ? foot : shin, out leg.Sole)) continue;
                leg.End = leg.HasAnkle ? leg.Ankle : leg.Sole;
                leg.Upper = (leg.Knee - leg.Hip).magnitude;
                leg.Lower = (leg.End - leg.Knee).magnitude;
                if (leg.Upper < 1e-4f || leg.Lower < 1e-4f) continue;
                Vector3 line = (leg.End - leg.Hip).normalized, off = Vector3.ProjectOnPlane(leg.Knee - leg.Hip, line);
                leg.Bend = off.magnitude > .007f * (leg.Upper + leg.Lower) ? off.normalized
                    : leg.HasAnkle ? Vector3.forward : Vector3.back;
                leg.Thigh.AddRange(hip); leg.Thigh.AddRange(thigh);
                leg.Shin.AddRange(knee); leg.Shin.AddRange(shin);
                leg.Foot.AddRange(ankle); leg.Foot.AddRange(foot);
                var housings = Of("piston_h");
                var rods = Of("piston_b");
                for (int i = 0; i < Mathf.Min(housings.Count, rods.Count); i++)
                {
                    leg.Thigh.Add(housings[i]);
                    leg.Shin.Add(rods[i]);
                    leg.Pistons.Add((housings[i], rods[i]));
                }
                leg.Sign = leg.Hip.x > 0f ? 1f : -1f;
                legs[found++] = leg;
            }
            if (found != 2)
            {
                pieces.Clear();
                return false;
            }
            foreach (var leg in legs)
            {
                foreach (var p in leg.Thigh) owned.Add(p.Part);
                foreach (var p in leg.Shin) owned.Add(p.Part);
                foreach (var p in leg.Foot) owned.Add(p.Part);
            }
            legLength = (legs[0].Upper + legs[0].Lower + legs[1].Upper + legs[1].Lower) * .5f;
            hipHeight = (legs[0].Hip.y + legs[1].Hip.y) * .5f;
            soleHeight = Mathf.Min(legs[0].Sole.y, legs[1].Sole.y);
            metres = Mathf.Abs(transform.lossyScale.y);
            maxSpeed = Mathf.Max(.5f, speed);
            ground = surface;
            hasRecoilPose = recoilPose;
            foreach (var side in new[] { "kiri", "kanan", "" })
            {
                var group = pieces.FindAll(p => p.Role == "arm" && p.Side == side);
                if (group.Count == 0) continue;
                var first = group.Find(p => p.Name.StartsWith("lengan")) ?? group.Find(p => p.Name.StartsWith("laras")) ?? group[0];
                armPivots[side] = first.RestPosition;
            }
            SetMode(useUnity);
            return true;
        }

        // Contact point of a foot (or a shin with a welded foot): centre of its lowest vertices, model space.
        private bool Sole(List<Piece> group, out Vector3 sole)
        {
            sole = default;
            var points = new List<Vector3>();
            foreach (var p in group)
            {
                var filter = p.Part.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                var m = Matrix4x4.TRS(p.RestPosition, p.RestRotation, p.Part.localScale);
                foreach (var v in filter.sharedMesh.vertices) points.Add(m.MultiplyPoint3x4(v));
            }
            if (points.Count == 0) return false;
            float low = float.MaxValue, high = float.MinValue, left = float.MaxValue, right = float.MinValue;
            foreach (var v in points) { low = Mathf.Min(low, v.y); high = Mathf.Max(high, v.y); }
            Vector3 sum = Vector3.zero;
            int count = 0;
            float front = float.MinValue, back = float.MaxValue;
            foreach (var v in points)
            {
                if (v.y > low + .12f * (high - low)) continue;
                sum += v;
                count++;
                left = Mathf.Min(left, v.x); right = Mathf.Max(right, v.x);
                back = Mathf.Min(back, v.z); front = Mathf.Max(front, v.z);
            }
            sole = sum / count;
            sole.y = low;
            footWidth = Mathf.Max(footWidth, right - left);
            footLengthLocal = Mathf.Max(footLengthLocal, front - back);
            return true;
        }

        private float footLengthLocal;

        internal void SetMode(bool useUnity)
        {
            active = useUnity;
            started = false;
            if (useUnity) return;
            foreach (var p in pieces)
                if (!hasRecoilPose(p.Part)) p.Part.SetLocalPositionAndRotation(p.RestPosition, p.RestRotation);
        }

        private float Yaw => transform.eulerAngles.y;

        private Vector3 Home(Leg leg, Vector3 lead, float yawLead)
        {
            Vector3 local = new(leg.Sole.x * metres, 0f, leg.Sole.z * metres);
            Vector3 p = transform.position + lead + Quaternion.Euler(0f, Yaw + yawLead, 0f) * local;
            p.y = ground(p);
            return p;
        }

        private Vector3 Normal(Vector3 p)
        {
            const float e = .25f;
            float dx = ground(p + Vector3.right * e) - ground(p - Vector3.right * e);
            float dz = ground(p + Vector3.forward * e) - ground(p - Vector3.forward * e);
            return new Vector3(-dx, 2f * e, -dz).normalized;
        }

        private void Begin()
        {
            started = true;
            lastPosition = transform.position;
            lastYaw = Yaw;
            velocity = Vector3.zero;
            foreach (var leg in legs)
            {
                leg.Plant = leg.Position = Home(leg, Vector3.zero, 0f);
                leg.PlantYaw = leg.Yaw = Yaw;
                leg.Swing = false;
                leg.Pitch = 0f;
            }
            baseline.X = 0f;
        }

        /// <summary>Called every frame after Recoil's piece poses are applied.</summary>
        internal void Present(float deltaTime)
        {
            if (!active || deltaTime <= 0f) return;
            if (!started) Begin();
            // Body motion from the (interpolated) model transform.
            Vector3 position = transform.position;
            Vector3 moved = position - lastPosition;
            moved.y = 0f;
            if (moved.magnitude > 4f * legLength * metres + maxSpeed * deltaTime * 3f) Begin();   // teleport
            Vector3 measured = moved / deltaTime;
            float follow = 1f - Mathf.Exp(-10f * deltaTime);
            Vector3 previousVelocity = velocity;
            velocity = Vector3.Lerp(velocity, measured, follow);
            accel = Mathf.Lerp(accel, Vector3.Dot(velocity - previousVelocity, transform.forward) / deltaTime, follow);
            yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(lastYaw, Yaw) / deltaTime, follow);
            lastPosition = position;
            lastYaw = Yaw;
            speed = velocity.magnitude;
            accumulator = Mathf.Min(accumulator + deltaTime, .1f);
            while (accumulator >= Tick)
            {
                accumulator -= Tick;
                Simulate();
            }
            Pose();
            if (Landings.Count > 16) Landings.RemoveRange(0, Landings.Count - 16);
        }

        private void Simulate()
        {
            float L = legLength * metres;
            float vfrac = Mathf.Clamp01(speed / maxSpeed);
            bool moving = speed > .05f * maxSpeed || Mathf.Abs(yawRate) > 12f;
            stopped = moving ? 0f : stopped + Tick;
            float duration = (.34f - .17f * vfrac) * Mathf.Sqrt(L / ReferenceLeg);
            runFraction = vfrac;
            Vector3 lead = velocity * (duration * .55f);
            float yawLead = yawRate * duration * .5f;
            var order = Err(legs[0], lead, yawLead) >= Err(legs[1], lead, yawLead) ? new[] { 0, 1 } : new[] { 1, 0 };
            foreach (int i in order)
            {
                var leg = legs[i];
                var other = legs[1 - i];
                Vector3 predicted = Home(leg, lead, yawLead);
                float predictedYaw = Yaw + yawLead;
                if (leg.Swing)
                {
                    leg.S += Tick / leg.Duration;
                    if (leg.S < .75f) { leg.To = predicted; leg.ToYaw = predictedYaw; }
                    if (leg.S >= 1f)
                    {
                        leg.Swing = false;
                        leg.Plant = leg.To;
                        leg.PlantYaw = leg.ToYaw;
                        bob.V -= legLength * (1.1f + 1.4f * vfrac);
                        upperPitch.V += .25f + .5f * vfrac;
                        armPitch.V += .5f + .8f * vfrac;
                        Landings.Add((leg.Plant, leg.PlantYaw, footWidth * metres, footLengthLocal * metres));
                    }
                    continue;
                }
                float error = Planar(leg.Plant - predicted).magnitude;
                float yawError = Mathf.Abs(Mathf.DeltaAngle(leg.PlantYaw, predictedYaw));
                float limit = moving ? L * (.28f + .10f * vfrac) : stopped > .15f ? L * .09f : float.MaxValue;
                // Walking alternates strictly; running may start the next step before the other foot lands.
                bool free = !other.Swing || (vfrac > .4f && other.S > .75f - .3f * vfrac);
                if (free && (error > limit || yawError > (moving ? 28f : 12f)))
                {
                    leg.Swing = true;
                    leg.S = 0f;
                    leg.Duration = duration;
                    leg.From = leg.Plant;
                    leg.FromYaw = leg.PlantYaw;
                    leg.To = predicted;
                    leg.ToYaw = predictedYaw;
                }
            }
            float swingSum = 0f, lat = 0f, rollTarget = 0f, twistTarget = 0f;
            foreach (var leg in legs)
            {
                if (leg.Swing)
                {
                    float s = leg.S, e = s * s * (3f - 2f * s), lift;
                    Vector3 p = Vector3.Lerp(leg.From, leg.To, e);
                    float distance = Planar(leg.To - leg.From).magnitude;
                    lift = Mathf.Min(L * (.10f + .12f * vfrac), .25f * L + .4f * distance) * Mathf.Pow(Mathf.Sin(Mathf.PI * s), .8f);
                    p.y = ground(p) + lift;
                    leg.Position = p;
                    leg.Yaw = leg.FromYaw + Mathf.DeltaAngle(leg.FromYaw, leg.ToYaw) * e;
                    leg.Pitch = 24f * Mathf.Sin(2f * Mathf.PI * s) * (.35f + .65f * vfrac);
                    float sine = Mathf.Sin(Mathf.PI * s);
                    swingSum += sine;
                    lat += -leg.Sign * legLength * .06f * sine;
                    rollTarget += -leg.Sign * 4f * Mathf.Deg2Rad * sine;
                    twistTarget += -leg.Sign * 6f * Mathf.Deg2Rad * sine;
                }
                else
                {
                    leg.Position = leg.Plant;
                    leg.Yaw = leg.PlantYaw;
                    leg.Pitch = 0f;
                }
            }
            float breath = moving ? 0f : legLength * .006f * Mathf.Sin(2f * Mathf.PI * .45f * clock);
            float bobTarget = swingSum * legLength * (.03f + .03f * vfrac) - legLength * .015f * vfrac - legLength * (.03f + .11f * vfrac) + breath;
            float bobAccel = bob.Acceleration(bobTarget);
            bob.Step(bobTarget);
            lateral.Step(lat * (1f - .5f * vfrac));
            roll.Step(rollTarget - Mathf.Clamp(yawRate * Mathf.Deg2Rad * vfrac * .12f, -.12f, .12f));
            twist.Step(twistTarget * (.3f + .7f * vfrac));
            Vector3 fwd = transform.forward;
            float slope = (ground(transform.position + fwd) - ground(transform.position - fwd)) * .5f;
            float lean = (5f * vfrac + 4f * Mathf.Clamp(accel / (maxSpeed * 2.5f), -1f, 1f)) * Mathf.Deg2Rad;
            pitch.Step(lean - .3f * Mathf.Atan(slope));
            upperPitch.Step(moving ? 0f : 1.2f * Mathf.Deg2Rad * Mathf.Sin(2f * Mathf.PI * .45f * clock), bobAccel * .002f / Mathf.Max(.01f, legLength));
            upperRoll.Step(-roll.X * .5f);
            armPitch.Step(0f, accel / (maxSpeed * 2.5f) * 8f + bobAccel * .004f / Mathf.Max(.01f, legLength));
            float planted = (ground(legs[0].Plant) + ground(legs[1].Plant)) * .5f - transform.position.y;
            baseline.Step(planted / metres);
            clock += Tick;
        }

        private float Err(Leg leg, Vector3 lead, float yawLead) => Planar(leg.Plant - Home(leg, lead, yawLead)).magnitude;
        private static Vector3 Planar(Vector3 v) => new(v.x, 0f, v.z);

        // Pelvis frame in model space: pos' = offset + pivot + R * (pos - pivot).
        private (Vector3 Offset, Quaternion Rotation) Pelvis() =>
            (new Vector3(lateral.X, baseline.X + bob.X - soleHeight, 0f),
             Quaternion.AngleAxis(twist.X * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(pitch.X * Mathf.Rad2Deg, Vector3.right)
             * Quaternion.AngleAxis(roll.X * Mathf.Rad2Deg, Vector3.forward));

        private Vector3 Apply((Vector3 Offset, Quaternion Rotation) frame, Vector3 pivot, Vector3 point) =>
            frame.Offset + pivot + frame.Rotation * (point - pivot);

        private Quaternion FootRotation(Leg leg)
        {
            Quaternion world = Quaternion.FromToRotation(Vector3.up, Normal(leg.Position)) * Quaternion.Euler(0f, leg.Yaw, 0f)
                * Quaternion.Euler(leg.Pitch, 0f, 0f);
            return Quaternion.Inverse(transform.rotation) * world;
        }

        private static Quaternion Frame(Vector3 direction, Vector3 side) => Quaternion.LookRotation(direction, side);

        private void Pose()
        {
            var pivot = new Vector3(0f, hipHeight, 0f);
            var P = Pelvis();
            // Keep every leg within reach: lower the pelvis when a foot target is too far.
            for (int pass = 0; pass < 3; pass++)
            {
                float drop = 0f;
                foreach (var leg in legs)
                {
                    Vector3 end = transform.InverseTransformPoint(leg.Position) + FootRotation(leg) * (leg.End - leg.Sole);
                    Vector3 hip = Apply(P, pivot, leg.Hip);
                    float reach = .985f * (leg.Upper + leg.Lower);
                    float h = new Vector2(end.x - hip.x, end.z - hip.z).magnitude;
                    float allowed = Mathf.Sqrt(Mathf.Max(0f, reach * reach - h * h));
                    drop = Mathf.Max(drop, hip.y - (end.y + allowed));
                }
                // Crouch at most 12 % of the leg beyond the normal stance; past that the trailing leg straightens.
                float floor = -legLength * (.03f + .11f * runFraction + .12f);
                drop = Mathf.Min(drop, bob.X - floor);
                if (drop <= 1e-5f) break;
                bob.X -= drop;
                P = Pelvis();
            }
            Quaternion U = P.Rotation * Quaternion.AngleAxis(-twist.X * .6f * Mathf.Rad2Deg, Vector3.up)
                * Quaternion.AngleAxis(upperPitch.X * Mathf.Rad2Deg, Vector3.right) * Quaternion.AngleAxis(upperRoll.X * Mathf.Rad2Deg, Vector3.forward);
            Quaternion upperOnly = Quaternion.Inverse(P.Rotation) * U;
            foreach (var p in pieces)
            {
                if (owned.Contains(p.Part)) continue;
                bool live = hasRecoilPose(p.Part);
                Vector3 basePosition = live ? p.Part.localPosition : p.RestPosition;
                Quaternion baseRotation = live ? p.Part.localRotation : p.RestRotation;
                Vector3 position = basePosition;
                Quaternion rotation = baseRotation;
                if (p.Role is "upper" or "arm")
                {
                    if (p.Role == "arm")
                    {
                        Vector3 arm = armPivots.TryGetValue(p.Side, out var a) ? a : armPivots.TryGetValue("", out var b) ? b : p.RestPosition;
                        Quaternion r = Quaternion.AngleAxis(armPitch.X * Mathf.Rad2Deg, Vector3.right);
                        position = arm + r * (position - arm);
                        rotation = r * rotation;
                    }
                    position = pivot + upperOnly * (position - pivot);
                    rotation = upperOnly * rotation;
                }
                p.Part.SetLocalPositionAndRotation(Apply(P, pivot, position), P.Rotation * rotation);
            }
            Vector3 sideAxis = P.Rotation * Vector3.right;
            foreach (var leg in legs)
            {
                Quaternion footRotation = FootRotation(leg);
                Vector3 end = transform.InverseTransformPoint(leg.Position) + footRotation * (leg.End - leg.Sole);
                Vector3 hip = Apply(P, pivot, leg.Hip);
                Vector3 d = end - hip;
                float reach = leg.Upper + leg.Lower - 1e-4f;
                float dist = Mathf.Clamp(d.magnitude, Mathf.Abs(leg.Upper - leg.Lower) + 1e-4f, reach);
                Vector3 u = d.normalized;
                Vector3 bend = Vector3.ProjectOnPlane(P.Rotation * leg.Bend, u);
                bend = bend.sqrMagnitude > 1e-8f ? bend.normalized : P.Rotation * Vector3.forward;
                float a = (leg.Upper * leg.Upper - leg.Lower * leg.Lower + dist * dist) / (2f * dist);
                float h = Mathf.Sqrt(Mathf.Max(0f, leg.Upper * leg.Upper - a * a));
                Vector3 knee = hip + u * a + bend * h;
                if (d.magnitude > reach) end = hip + u * dist;
                Quaternion qt = Frame(knee - hip, sideAxis) * Quaternion.Inverse(Frame(leg.Knee - leg.Hip, Vector3.right));
                Quaternion qs = Frame(end - knee, sideAxis) * Quaternion.Inverse(Frame(leg.End - leg.Knee, Vector3.right));
                foreach (var p in leg.Thigh)
                    p.Part.SetLocalPositionAndRotation(hip + qt * (p.RestPosition - leg.Hip), qt * p.RestRotation);
                foreach (var p in leg.Shin)
                    p.Part.SetLocalPositionAndRotation(knee + qs * (p.RestPosition - leg.Knee), qs * p.RestRotation);
                if (leg.HasAnkle)
                    foreach (var p in leg.Foot)
                        p.Part.SetLocalPositionAndRotation(end + footRotation * (p.RestPosition - leg.Ankle), footRotation * p.RestRotation);
                foreach (var (housing, rod) in leg.Pistons)
                {
                    Vector3 hw = hip + qt * (housing.RestPosition - leg.Hip), rw = knee + qs * (rod.RestPosition - leg.Knee);
                    Vector3 axis = rod.RestPosition - housing.RestPosition;
                    housing.Part.localRotation = Quaternion.FromToRotation(qt * axis, rw - hw) * qt * housing.RestRotation;
                    rod.Part.localRotation = Quaternion.FromToRotation(qs * -axis, hw - rw) * qs * rod.RestRotation;
                }
            }
        }
    }
}
