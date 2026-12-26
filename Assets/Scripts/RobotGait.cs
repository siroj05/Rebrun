using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Procedural walk for every two- or four-legged robot, the same rule as Tools/demo_gerak_robot.py (Blender demo).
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
            // This frame's pose while a clip is played (ClipPose), before it is written to the part.
            internal Vector3 Position;
            internal Quaternion Rotation;
        }

        private sealed class Leg
        {
            internal string Side, Row;
            // Legs that may not lift while this one swings: the other leg of a biped; on a four-legged robot the
            // side and front/back neighbours, so diagonal pairs step together (trot).
            internal readonly List<Leg> Neighbours = new();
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
        private readonly List<Leg> legs = new();
        private readonly Dictionary<string, Vector3> armPivots = new();
        private readonly HashSet<Transform> owned = new();
        private Func<Transform, bool> hasRecoilPose;
        private Func<Vector3, float> ground;
        // body: length that scales the pelvis motion. A biped's legs hang under the hip, so it equals legLength;
        // a spider's legs reach out sideways, so its body motion follows the hip height instead.
        private float legLength, body, hipHeight, soleHeight, metres, maxSpeed, footWidth;
        private Spring bob = new(260f, .55f), lateral = new(120f, .8f), roll = new(150f, .7f), twist = new(150f, .7f),
            pitch = new(90f, .8f), upperPitch = new(140f, .35f), upperRoll = new(140f, .4f), armPitch = new(70f, .25f),
            baseline = new(60f, 1f);
        private bool active, started, quadruped;
        private float runFraction, accumulator, clock, stopped, yawRate, speed, accel, lastYaw;
        private Vector3 velocity, lastPosition;

        /// <summary>World positions of feet that just landed (consumed by the track marks).</summary>
        internal readonly List<(Vector3 Position, float Yaw, float Width, float Length)> Landings = new();
        internal IEnumerable<Transform> DriveParts => owned;
        internal bool Owns(Transform part) => active && owned.Contains(part);
        internal float Stoop => stooped;
        internal string Describe()
        {
            if (clip != null)
                return $"clip stride {clip.stride:0.00} phase {travel / clip.stride:0.00} weight {weight:0.00} speed {speed:0.00} "
                    + $"pelvisY {(pelvisTrack != null ? pelvisTrack.Piece.Part.localPosition.y : 0f):0.000} tilt {Quaternion.Angle(Quaternion.identity, tilt):0.0} sink {sink:0.00} stoop {stooped:0.000}";
            var l = legs[0];
            return $"L {legLength:0.00} hipY {hipHeight:0.00} soleY {soleHeight:0.00} scale {transform.lossyScale} rot {transform.rotation.eulerAngles} "
                + $"bob {bob.X:0.00} base {baseline.X:0.00} lat {lateral.X:0.00} pitch {pitch.X:0.00} active {active} started {started} "
                + $"foot0 {transform.InverseTransformPoint(legs[0].Position)} foot1 {transform.InverseTransformPoint(legs[1].Position)} "
                + $"thighPos {legs[0].Thigh[0].Part.localPosition} restThigh {legs[0].Thigh[0].RestPosition} speed {speed:0.00}";
        }

        private static string RoleOf(string name)
        {
            // Sniper Mech F1 camouflage nets (ghillie_paha_*, ghillie_laras): decoration riding a segment, not a bone.
            if (name.StartsWith("ghillie")) return "upper";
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
        private static string RowOf(string name) =>
            name.Contains("depan") ? "depan" : name.Contains("tengah") ? "tengah" : name.Contains("belakang") ? "belakang" : "";

        /// <summary>Find the legs (two, four named depan / belakang, or six with tengah); false (and nothing changes) otherwise.
        /// Six-legged robots walk only with a gait clip (UseClip); the procedural walk is written for two or four.</summary>
        internal bool Configure(IReadOnlyDictionary<string, Transform> parts, float speed, Func<Vector3, float> surface,
            Func<Transform, bool> recoilPose, bool useUnity)
        {
            foreach (var pair in parts)
                pieces.Add(new Piece
                {
                    Part = pair.Value, Name = pair.Key, Role = RoleOf(pair.Key), Side = SideOf(pair.Key),
                    RestPosition = pair.Value.localPosition, RestRotation = pair.Value.localRotation
                });
            bool fourLegs = pieces.Exists(p => p.Role == "thigh" && RowOf(p.Name) != "");
            quadruped = fourLegs;
            bool sixLegs = fourLegs && pieces.Exists(p => p.Role == "thigh" && RowOf(p.Name) == "tengah");
            foreach (var row in sixLegs ? new[] { "depan", "tengah", "belakang" } : fourLegs ? new[] { "depan", "belakang" } : new[] { "" })
            foreach (var side in new[] { "kiri", "kanan" })
            {
                List<Piece> Of(string role) => pieces.FindAll(p => p.Side == side && p.Role == role && RowOf(p.Name) == row);
                var thigh = Of("thigh");
                var shin = Of("shin");
                if (thigh.Count == 0 || shin.Count == 0) continue;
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
                leg.Side = side;
                leg.Row = row;
                legs.Add(leg);
            }
            if (legs.Count != (sixLegs ? 6 : fourLegs ? 4 : 2))
            {
                pieces.Clear();
                legs.Clear();
                return false;
            }
            legLength = hipHeight = 0f;
            soleHeight = float.MaxValue;
            foreach (var leg in legs)
            {
                foreach (var p in leg.Thigh) owned.Add(p.Part);
                foreach (var p in leg.Shin) owned.Add(p.Part);
                foreach (var p in leg.Foot) owned.Add(p.Part);
                foreach (var other in legs)
                    if (other != leg && (other.Side == leg.Side || other.Row == leg.Row)) leg.Neighbours.Add(other);
                legLength += (leg.Upper + leg.Lower) / legs.Count;
                hipHeight += leg.Hip.y / legs.Count;
                soleHeight = Mathf.Min(soleHeight, leg.Sole.y);
            }
            body = fourLegs ? Mathf.Min(legLength, 1.3f * (hipHeight - soleHeight)) : legLength;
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

        // ----- Keyframed walk (Blender demo played 1:1) -----
        // A unit with Resources/Faction2/Gaits/<model>.json walks with the poses exported from its Blender demo
        // (e.g. blender-assets/skirmisher-railgun-f2/ekspor_jalan_rail.py) instead of the procedural rule
        // (user 2026-12-09: "cara jalan harus sama persis ketika di game"; the procedural legs looked bad on them).
        // The pose is looked up by distance walked (clip `dist` table), so every foot lands where it does in Blender.
        // Slopes (user: "mainin elevasinya kalau ada tanjakan"): the hull tilts with part of the slope, each leg is
        // re-solved (two bones, the clip's own knee bend) so its foot reaches the ground under it, and the sole lies
        // on the ground. On flat ground this changes nothing.
        // attach (optional): a leg piece other than thigh / shin / foot (hip joint, knee guard, piston, ankle, toe; Gatling
        // Walker F1, 2026-12-20) plays its clip pose too, riding that IK segment ("thigh", "shin", "foot") or the hull
        // ("pelvis") of its own side. On flat ground the IK equals the clip, so every piece plays the Blender pose 1:1.
        // upper (optional, parents first; Riot Robot F2, 2026-12-24): how the torso, arms and shield turn against the piece they
        // are mounted on while the robot walks, on top of Recoil's aim. carries: every piece mounted on it.
        // steady: while the robot aims, this arm keeps the direction Recoil gives it, whatever the body does under it. It aims
        // when its script lifts the piece `aim` against `aimBase` (the shield; aimAngle = degrees when it is up).
        // crouch (optional; Anti-Swarm Robot F2, 2026-12-25): metres the hips go down while the robot aims standing still.
        // calm (optional; Rail Skirmisher F2, 2026-12-25): the part of a piece's nod and roll that is gone while the robot aims.
        // Its yaw stays whole: that is what keeps the torso straight over turning hips.
        // rise (optional; Anti-Armour Mech F2, 2026-12-26): metres the piece goes up on the one that carries it. Its torso rides a ring
        // that lifts it while it turns, so that its corners pass over the hip plates.
        [Serializable] private sealed class ClipPiece { public string name, attach; public float[] rest, pos, rot; }
        [Serializable] private sealed class ClipUpper { public string name; public bool steady; public float calm; public string[] carries; public float[] rot, rise; }
        [Serializable] private sealed class ClipData { public float stride, speed; public int samples; public float[] dist; public ClipPiece[] pieces;
            public ClipUpper[] upper; public string aim, aimBase; public float aimAngle, crouch; }

        private sealed class ClipTrack
        {
            internal Piece Piece;
            internal Vector3 RestPosition;
            internal Quaternion RestRotation;
            internal Vector3[] Position;
            internal Quaternion[] Rotation;
        }

        private sealed class ClipLeg
        {
            internal ClipTrack Thigh, Shin, Foot;
            internal float Upper, Lower;
            internal string Side;
            // This frame's solved segments (model space), for the attached pieces.
            internal Vector3 HipAt, KneeAt, AnkleAt;
            internal Quaternion ThighRot, ShinRot, FootRot;
        }

        private sealed class ClipExtra
        {
            internal ClipTrack Track;
            internal ClipLeg Leg;     // null: rides the hull
            internal string Attach;
        }

        private readonly List<ClipExtra> clipExtras = new();

        private sealed class ClipSway
        {
            internal Piece Piece;
            internal List<Piece> Carried;
            internal Quaternion[] Rotation;
            internal float[] Rise;
            internal bool Steady;
            internal float Calm;
            internal Quaternion Aimed;     // Recoil's direction this frame

            // Turn the piece about its own pivot, with everything mounted on it.
            internal void Turn(Quaternion by)
            {
                Piece.Rotation = by * Piece.Rotation;
                foreach (var c in Carried)
                {
                    c.Position = Piece.Position + by * (c.Position - Piece.Position);
                    c.Rotation = by * c.Rotation;
                }
            }

            internal void Lift(float metres)
            {
                Piece.Position.y += metres;
                foreach (var c in Carried) c.Position.y += metres;
            }
        }

        private readonly List<ClipSway> clipSways = new();
        private Piece aimPiece, aimBase;

        private const float BodyTilt = .6f;
        private ClipData clip;
        private readonly List<ClipTrack> tracks = new();
        private readonly List<ClipLeg> clipLegs = new();
        private ClipTrack pelvisTrack;
        private float travel, weight;
        private Quaternion tilt = Quaternion.identity;
        private float sink, stooped;      // metres: legs that cannot reach, knees that bend while it aims

        /// <summary>Use the keyframed walk from a gait clip (JSON). False (procedural walk stays) if it does not fit.</summary>
        internal bool UseClip(string json)
        {
            var data = JsonUtility.FromJson<ClipData>(json);
            if (data == null || data.samples < 2 || data.stride <= 0f || data.pieces == null) return false;
            if (data.dist == null || data.dist.Length != data.samples)
            {
                data.dist = new float[data.samples];
                for (int i = 0; i < data.samples; i++) data.dist[i] = data.stride * i / data.samples;
            }
            var made = new List<ClipTrack>();
            var attachOf = new Dictionary<ClipTrack, string>();
            foreach (var c in data.pieces)
            {
                var piece = pieces.Find(p => p.Name == c.name);
                if (piece == null || c.rest.Length != 7 || c.pos.Length != 3 * data.samples || c.rot.Length != 4 * data.samples)
                    return false;
                var t = new ClipTrack
                {
                    Piece = piece, RestPosition = new Vector3(c.rest[0], c.rest[1], c.rest[2]),
                    RestRotation = new Quaternion(c.rest[3], c.rest[4], c.rest[5], c.rest[6]),
                    Position = new Vector3[data.samples], Rotation = new Quaternion[data.samples]
                };
                for (int i = 0; i < data.samples; i++)
                {
                    t.Position[i] = new Vector3(c.pos[3 * i], c.pos[3 * i + 1], c.pos[3 * i + 2]);
                    t.Rotation[i] = new Quaternion(c.rot[4 * i], c.rot[4 * i + 1], c.rot[4 * i + 2], c.rot[4 * i + 3]);
                }
                made.Add(t);
                if (!string.IsNullOrEmpty(c.attach)) attachOf[t] = c.attach;
            }
            var legTracks = new List<ClipLeg>();
            foreach (var leg in legs)
            {
                ClipTrack Of(List<Piece> group, string role) => made.Find(t => group.Contains(t.Piece) && t.Piece.Role == role);
                var l = new ClipLeg { Thigh = Of(leg.Thigh, "thigh"), Shin = Of(leg.Shin, "shin"), Foot = Of(leg.Foot, "foot"), Side = leg.Side };
                if (l.Thigh == null || l.Shin == null || l.Foot == null) return false;
                l.Upper = (l.Shin.RestPosition - l.Thigh.RestPosition).magnitude;
                l.Lower = (l.Foot.RestPosition - l.Shin.RestPosition).magnitude;
                legTracks.Add(l);
            }
            clip = data;
            tracks.Clear();
            tracks.AddRange(made);
            pelvisTrack = tracks.Find(t => t.Piece.Role == "pelvis");
            tracks.Remove(pelvisTrack);
            clipLegs.Clear();
            clipLegs.AddRange(legTracks);
            clipExtras.Clear();
            foreach (var t in tracks)
            {
                if (!attachOf.TryGetValue(t, out var attach) || legTracks.Exists(l => l.Thigh == t || l.Shin == t || l.Foot == t))
                    continue;
                var leg = attach == "pelvis" ? null : legTracks.Find(l => l.Side == t.Piece.Side);
                if (attach != "pelvis" && leg == null) return false;
                clipExtras.Add(new ClipExtra { Track = t, Leg = leg, Attach = attach });
            }
            owned.Clear();
            foreach (var t in tracks) owned.Add(t.Piece.Part);
            clipSways.Clear();
            foreach (var u in data.upper ?? Array.Empty<ClipUpper>())
            {
                var piece = pieces.Find(p => p.Name == u.name);
                if (piece == null || u.rot.Length != 4 * data.samples) return false;
                var sway = new ClipSway
                {
                    Piece = piece, Steady = u.steady, Calm = u.calm, Rotation = new Quaternion[data.samples],
                    Rise = u.rise != null && u.rise.Length == data.samples ? u.rise : null,
                    Carried = pieces.FindAll(p => Array.IndexOf(u.carries, p.Name) >= 0)
                };
                for (int i = 0; i < data.samples; i++)
                    sway.Rotation[i] = new Quaternion(u.rot[4 * i], u.rot[4 * i + 1], u.rot[4 * i + 2], u.rot[4 * i + 3]);
                clipSways.Add(sway);
            }
            aimPiece = pieces.Find(p => p.Name == data.aim);
            aimBase = pieces.Find(p => p.Name == data.aimBase);
            return true;
        }

        // Ground normal around a world point (metres), in model space.
        private Vector3 LocalNormal(Vector3 world, float e)
        {
            float dx = ground(world + Vector3.right * e) - ground(world - Vector3.right * e);
            float dz = ground(world + Vector3.forward * e) - ground(world - Vector3.forward * e);
            return Quaternion.Inverse(transform.rotation) * new Vector3(-dx, 2f * e, -dz).normalized;
        }

        private void ClipPresent(float deltaTime, bool draw)
        {
            Vector3 position = transform.position, moved = position - lastPosition;
            moved.y = 0f;
            float turned = Mathf.DeltaAngle(lastYaw, Yaw) * Mathf.Deg2Rad;
            lastPosition = position;
            lastYaw = Yaw;
            if (moved.magnitude > 4f * clip.stride) moved = Vector3.zero;   // teleport
            float forward = Vector3.Dot(moved, transform.forward);
            // Forward travel plays the cycle forward, backing up plays it backward; turning in place steps too.
            float step = (forward >= 0f ? 1f : -1f) * moved.magnitude + Mathf.Abs(turned) * .5f * clip.stride / Mathf.PI;
            travel = Mathf.Repeat(travel + step / metres, clip.stride);
            float follow = 1f - Mathf.Exp(-10f * deltaTime);
            speed = Mathf.Lerp(speed, moved.magnitude / deltaTime, follow);
            yawRate = Mathf.Lerp(yawRate, turned * Mathf.Rad2Deg / deltaTime, follow);
            bool moving = speed > .08f || Mathf.Abs(yawRate) > 10f;
            // The demo starts and stops a walk in about 0.4 s.
            weight = Mathf.MoveTowards(weight, moving ? 1f : 0f, deltaTime / .4f);
            if (draw) ClipPose(deltaTime);
            else clipStale = true;
        }

        private bool clipStale;   // not posed lately: hull tilt and height start at their targets

        private void ClipPose(float deltaTime)
        {
            Vector3 position = transform.position;
            bool snap = clipStale;
            clipStale = false;
            float w = weight * weight * (3f - 2f * weight);

            // Sample index from the distance table (pose by distance, like the demo).
            int n = clip.samples, a = n - 1;
            for (int i = 0; i < n - 1; i++)
                if (travel < clip.dist[i + 1]) { a = i; break; }
            int b = (a + 1) % n;
            float end = b == 0 ? clip.stride : clip.dist[b];
            float f = Mathf.Clamp01((travel - clip.dist[a]) / Mathf.Max(1e-5f, end - clip.dist[a]));
            Vector3 Pos(ClipTrack t) => Vector3.Lerp(t.RestPosition, Vector3.Lerp(t.Position[a], t.Position[b], f), w);
            // Rotation relative to the clip's rest (the mesh rest is identity in model space).
            Quaternion Rot(ClipTrack t) =>
                Quaternion.Slerp(t.RestRotation, Quaternion.Slerp(t.Rotation[a], t.Rotation[b], f), w) * Quaternion.Inverse(t.RestRotation);

            // Hull tilt: part of the ground slope under the body, smoothed.
            Quaternion full = Quaternion.FromToRotation(Vector3.up, LocalNormal(position, 1.2f * metres));
            tilt = Quaternion.Slerp(tilt, Quaternion.Slerp(Quaternion.identity, full, BodyTilt), snap ? 1f : 1f - Mathf.Exp(-6f * deltaTime));
            Vector3 pivot = pelvisTrack != null ? pelvisTrack.RestPosition : new Vector3(0f, hipHeight, 0f);
            Quaternion Now(Piece p) => hasRecoilPose(p.Part) ? p.Part.localRotation : p.RestRotation;
            float aiming = aimPiece == null || aimBase == null || clip.aimAngle <= 0f ? 0f
                : Mathf.Clamp01(Quaternion.Angle(Now(aimBase), Now(aimPiece)) / clip.aimAngle);
            float stoop = stooped = clip.crouch * aiming * (1f - w);
            Vector3 Body(Vector3 p) => pivot + tilt * (p - pivot) + Vector3.down * (sink + stoop);

            // Foot targets: the clip's foot, raised or lowered to the ground under it.
            float originY = position.y;
            var targets = new Vector3[clipLegs.Count];
            float drop = 0f;
            for (int i = 0; i < clipLegs.Count; i++)
            {
                var l = clipLegs[i];
                Vector3 foot = Pos(l.Foot);
                float g = (ground(transform.TransformPoint(foot)) - originY) / metres;
                targets[i] = foot + Vector3.up * g;
                Vector3 hip = Body(Pos(l.Thigh)) + Vector3.up * sink;
                drop = Mathf.Max(drop, (targets[i] - hip).magnitude - .99f * (l.Upper + l.Lower));
            }
            // Lower the hull when a leg cannot reach (steep slopes), back up when it can.
            sink = Mathf.Lerp(sink, Mathf.Max(0f, drop), snap ? 1f : 1f - Mathf.Exp(-12f * deltaTime));

            for (int i = 0; i < clipLegs.Count; i++)
            {
                var l = clipLegs[i];
                Vector3 h0 = Pos(l.Thigh), k0 = Pos(l.Shin), a0 = Pos(l.Foot);
                Vector3 hip = Body(h0), kneeHint = Body(k0), target = targets[i];
                Vector3 d = target - hip;
                float reach = l.Upper + l.Lower - 1e-4f;
                float dist = Mathf.Clamp(d.magnitude, Mathf.Abs(l.Upper - l.Lower) + 1e-4f, reach);
                Vector3 u = d.normalized;
                Vector3 bend = Vector3.ProjectOnPlane(kneeHint - hip, u), knees = bend;
                bend = bend.sqrMagnitude > 1e-8f ? bend.normalized : tilt * Vector3.forward;
                float along = (l.Upper * l.Upper - l.Lower * l.Lower + dist * dist) / (2f * dist);
                float side = Mathf.Sqrt(Mathf.Max(0f, l.Upper * l.Upper - along * along));
                if (stoop > 0f)
                {
                    // Knees that bend for the stoop go straight ahead, not further out, as in the demo. Knees behind the hip (Anti-Armour
                    // Mech F2) go straight back instead.
                    Vector3 ahead = Vector3.ProjectOnPlane(tilt * Vector3.forward, u).normalized;
                    if (Vector3.Dot(knees, ahead) < 0f) ahead = -ahead;
                    Vector3 across = knees - ahead * Vector3.Dot(knees, ahead);
                    Vector3 bent = across + ahead * Mathf.Sqrt(Mathf.Max(1e-8f, side * side - across.sqrMagnitude));
                    bend = Vector3.Slerp(bend, bent.normalized, stoop / clip.crouch);
                }
                Vector3 knee = hip + u * along + bend * side;
                Vector3 ankle = hip + u * dist;
                Quaternion thigh = Quaternion.FromToRotation(tilt * (k0 - h0), knee - hip) * tilt * Rot(l.Thigh);
                Quaternion shinBase = Quaternion.FromToRotation(tilt * (k0 - h0), knee - hip) * tilt;
                Quaternion shin = Quaternion.FromToRotation(shinBase * (a0 - k0), ankle - knee) * shinBase * Rot(l.Shin);
                if (stoop > 0f)
                {
                    // The stoop folds the leg about its own knee axis; the shortest turn alone would also twist the thigh.
                    Vector3 axis = tilt * (Rot(l.Thigh) * Vector3.right);
                    Quaternion Fold(Vector3 from, Vector3 to) =>
                        Quaternion.LookRotation(to, axis) * Quaternion.Inverse(Quaternion.LookRotation(tilt * from, axis)) * tilt;
                    float share = stoop / clip.crouch;
                    thigh = Quaternion.Slerp(thigh, Fold(k0 - h0, knee - hip) * Rot(l.Thigh), share);
                    shin = Quaternion.Slerp(shin, Fold(a0 - k0, ankle - knee) * Rot(l.Shin), share);
                }
                // The sole lies on the ground under the foot.
                Quaternion sole = Quaternion.FromToRotation(Vector3.up, LocalNormal(transform.TransformPoint(ankle), .3f * metres));
                l.Thigh.Piece.Part.SetLocalPositionAndRotation(hip, thigh * l.Thigh.Piece.RestRotation);
                l.Shin.Piece.Part.SetLocalPositionAndRotation(knee, shin * l.Shin.Piece.RestRotation);
                l.Foot.Piece.Part.SetLocalPositionAndRotation(ankle, sole * Rot(l.Foot) * l.Foot.Piece.RestRotation);
                (l.HipAt, l.KneeAt, l.AnkleAt, l.ThighRot, l.ShinRot, l.FootRot) = (hip, knee, ankle, thigh, shin, sole * Rot(l.Foot));
            }

            // Attached leg pieces: their clip pose carried by the segment's change from clip to solved pose.
            foreach (var e in clipExtras)
            {
                Vector3 at3 = Pos(e.Track);
                Quaternion rot3 = Rot(e.Track);
                if (e.Leg == null)
                {
                    at3 = Body(at3);
                    rot3 = tilt * rot3;
                }
                else
                {
                    var (segment, at, solved) = e.Attach switch
                    {
                        "foot" => (e.Leg.Foot, e.Leg.AnkleAt, e.Leg.FootRot),
                        "shin" => (e.Leg.Shin, e.Leg.KneeAt, e.Leg.ShinRot),
                        _ => (e.Leg.Thigh, e.Leg.HipAt, e.Leg.ThighRot)
                    };
                    Quaternion carry = solved * Quaternion.Inverse(Rot(segment));
                    at3 = at + carry * (at3 - Pos(segment));
                    rot3 = carry * rot3;
                }
                e.Track.Piece.Part.SetLocalPositionAndRotation(at3, rot3 * e.Track.Piece.RestRotation);
            }

            // Everything else (pelvis, turret, pods, muzzles) keeps Recoil's pose and rides the pelvis motion and tilt.
            Vector3 offset = Vector3.zero;
            Quaternion turn = Quaternion.identity;
            if (pelvisTrack != null)
            {
                offset = Pos(pelvisTrack) - pelvisTrack.RestPosition;
                turn = Rot(pelvisTrack);
            }
            foreach (var p in pieces)
            {
                if (owned.Contains(p.Part)) continue;
                bool live = hasRecoilPose(p.Part);
                p.Position = live ? p.Part.localPosition : p.RestPosition;
                p.Rotation = live ? p.Part.localRotation : p.RestRotation;
            }
            // The walk's own turns of the torso and arms, on top of Recoil's aim.
            foreach (var s in clipSways) s.Aimed = s.Piece.Rotation;
            foreach (var s in clipSways)
            {
                Quaternion sway = Quaternion.Slerp(s.Rotation[a], s.Rotation[b], f);
                if (s.Calm > 0f && aiming > 0f)
                {
                    var yaw = new Quaternion(0f, sway.y, 0f, sway.w).normalized;
                    sway = yaw * Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(yaw) * sway, 1f - s.Calm * aiming);
                }
                sway = Quaternion.Slerp(Quaternion.identity, sway, w);
                s.Turn(s.Piece.Rotation * sway * Quaternion.Inverse(s.Piece.Rotation));
                if (s.Rise != null) s.Lift(Mathf.Lerp(s.Rise[a], s.Rise[b], f) * w);
            }
            foreach (var p in pieces)
            {
                if (owned.Contains(p.Part)) continue;
                p.Position = Body(offset + pivot + turn * (p.Position - pivot));
                p.Rotation = tilt * turn * p.Rotation;
            }
            // The barrel of an aiming robot points where the rounds go: Recoil's direction on the full slope.
            if (aiming > 0f)
                foreach (var s in clipSways)
                    if (s.Steady)
                        s.Turn(Quaternion.Slerp(Quaternion.identity, full * s.Aimed * Quaternion.Inverse(s.Piece.Rotation), aiming));
            foreach (var p in pieces)
                if (!owned.Contains(p.Part)) p.Part.SetLocalPositionAndRotation(p.Position, p.Rotation);
        }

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
        /// <param name="draw">False out of view: the walk and its footprints go on, the pieces are not moved.</param>
        internal void Present(float deltaTime, bool draw = true)
        {
            if (!active || deltaTime <= 0f) return;
            if (!started) Begin();
            if (clip != null)
            {
                ClipPresent(deltaTime, draw);
                return;
            }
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
            if (draw) Pose();
            if (Landings.Count > 16) Landings.RemoveRange(0, Landings.Count - 16);
        }

        /// <summary>Back in view between two Presents: pose the pieces for the current state.</summary>
        internal void Redraw()
        {
            if (!active || !started) return;
            if (clip != null) ClipPose(0f);
            else Pose();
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
            // Furthest-behind foot first (stable for ties, so a biped keeps its old order).
            order.Clear();
            for (int i = 0; i < legs.Count; i++) order.Add((-Err(legs[i], lead, yawLead), i));
            order.Sort();
            foreach (var (_, i) in order)
            {
                var leg = legs[i];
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
                        bob.V -= body * (1.1f + 1.4f * vfrac) * share;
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
                bool free = leg.Neighbours.TrueForAll(other => !other.Swing || (vfrac > .4f && other.S > .75f - .3f * vfrac));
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
                    // Step height follows the body, not the leg: a spider's long legs would lift the feet half a metre.
                    float B = body * metres;
                    lift = Mathf.Min(B * (.10f + .12f * vfrac), .25f * B + .4f * distance) * Mathf.Pow(Mathf.Sin(Mathf.PI * s), .8f);
                    p.y = ground(p) + lift;
                    leg.Position = p;
                    leg.Yaw = leg.FromYaw + Mathf.DeltaAngle(leg.FromYaw, leg.ToYaw) * e;
                    leg.Pitch = (quadruped ? 6f : 24f) * Mathf.Sin(2f * Mathf.PI * s) * (.35f + .65f * vfrac);
                    float sine = Mathf.Sin(Mathf.PI * s);
                    swingSum += sine * share;
                    lat += -leg.Sign * body * .06f * sine * share;
                    rollTarget += -leg.Sign * 4f * Mathf.Deg2Rad * sine * share;
                    twistTarget += -leg.Sign * 6f * Mathf.Deg2Rad * sine * share;
                }
                else
                {
                    leg.Position = leg.Plant;
                    leg.Yaw = leg.PlantYaw;
                    leg.Pitch = 0f;
                }
            }
            float breath = moving ? 0f : body * .006f * Mathf.Sin(2f * Mathf.PI * .45f * clock);
            float bobTarget = swingSum * body * (.03f + .03f * vfrac) - body * .015f * vfrac - body * (.03f + .11f * vfrac) + breath;
            float bobAccel = bob.Acceleration(bobTarget);
            bob.Step(bobTarget);
            lateral.Step(lat * (1f - .5f * vfrac));
            roll.Step(rollTarget - Mathf.Clamp(yawRate * Mathf.Deg2Rad * vfrac * .12f, -.12f, .12f));
            twist.Step(twistTarget * (.3f + .7f * vfrac));
            Vector3 fwd = transform.forward;
            float slope = (ground(transform.position + fwd) - ground(transform.position - fwd)) * .5f;
            // A biped leans into its run; a four-legged walker keeps its hull level (user 2026-12-09).
            float lean = quadruped ? 0f : (5f * vfrac + 4f * Mathf.Clamp(accel / (maxSpeed * 2.5f), -1f, 1f)) * Mathf.Deg2Rad;
            pitch.Step(lean - .3f * Mathf.Atan(slope));
            upperPitch.Step(moving ? 0f : 1.2f * Mathf.Deg2Rad * Mathf.Sin(2f * Mathf.PI * .45f * clock), bobAccel * .002f / Mathf.Max(.01f, body));
            upperRoll.Step(-roll.X * .5f);
            armPitch.Step(0f, accel / (maxSpeed * 2.5f) * 8f + bobAccel * .004f / Mathf.Max(.01f, body));
            float planted = -transform.position.y;
            foreach (var leg in legs) planted += ground(leg.Plant) / legs.Count;
            baseline.Step(planted / metres);
            clock += Tick;
        }

        // Per-leg weight of the body motion: a biped's two legs give the old full amount, four legs half each.
        private float share => 2f / legs.Count;
        private readonly List<(float, int)> order = new();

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
                float floor = -body * (.03f + .11f * runFraction + .12f);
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
