using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Construction arms of a builder (Engineer F2 "73"): each arm turns on its turntable, lifts at the hinge and dips its
    /// head so the barrel points exactly at the spot its laser works on. Without work the arms fold back to the modelled pose.
    /// </summary>
    internal sealed class BuilderArms : MonoBehaviour
    {
        private const float YawSpeed = 110f, PitchSpeed = 80f, WorkLift = 23f, RestAfter = .25f;

        private sealed class Arm
        {
            internal Transform Turntable, Hinge, Head, Barrel, Tip;
            internal Vector3 TurntableAt, HingeAt, HeadOffset, BarrelOffset, TipOffset;   // offsets in the rest pose
            internal float Yaw, Lift, Dip, AimedAt = -10f;
            internal bool Resting = true;
        }

        private readonly List<Arm> arms = new();
        private Transform chassis;
        private float restAngle;
        private Vector2 cabEdge;
        private Vector3 cabRoof;

        internal int Count => arms.Count;

        internal void Configure(TrackedVehicleMotion.Rig rig, IReadOnlyDictionary<string, Transform> parts, Transform hull)
        {
            (chassis, restAngle, cabEdge, cabRoof) = (hull, rig.ArmAngle, rig.CabEdge, rig.CabRoof);
            foreach (var names in rig.Arms)
            {
                var arm = new Arm { Turntable = parts[names[0]], Hinge = parts[names[1]], Head = parts[names[2]], Barrel = parts[names[3]], Tip = parts[names[4]] };
                arm.TurntableAt = arm.Turntable.localPosition;
                arm.HingeAt = arm.Hinge.localPosition;
                arm.HeadOffset = arm.Head.localPosition - arm.HingeAt;
                arm.BarrelOffset = arm.Barrel.localPosition - arm.Head.localPosition;
                arm.TipOffset = arm.Tip.localPosition - arm.Head.localPosition;
                arms.Add(arm);
            }
        }

        internal Vector3 Tip(int index) => arms[index].Tip.position;
        internal Vector3 Along(int index) => arms[index].Barrel.forward;

        /// Which side of the vehicle the arm stands on (-1 left, 1 right), seen along a direction in the world.
        internal float Side(int index, Vector3 along) =>
            Mathf.Sign(arms[index].HingeAt.x) * Mathf.Sign(chassis.InverseTransformDirection(along).x);

        /// Metres to move the work point along "along" so the laser of the arm behind the cab passes outside the cab.
        internal float CabClearance(int index, Vector3 point, Vector3 along)
        {
            var arm = arms[index];
            float side = Mathf.Sign(cabEdge.x);
            if (arm.HingeAt.x * side <= 0f) return 0f;
            Vector3 local = chassis.InverseTransformPoint(point), step = chassis.InverseTransformDirection(along);
            float ahead = local.z - arm.HingeAt.z;
            if (ahead < cabEdge.y - arm.HingeAt.z || Mathf.Abs(step.x) < .3f) return 0f;
            float least = arm.HingeAt.x + (cabEdge.x - arm.HingeAt.x) / (cabEdge.y - arm.HingeAt.z) * ahead;
            float missing = (least - local.x) * side;
            return missing <= 0f ? 0f : missing * side / step.x;
        }

        /// Metres to raise the work point so the laser of the arm behind the cab passes over the roof (0 when it is beside it).
        internal float RoofClearance(int index, Vector3 point)
        {
            var arm = arms[index];
            float side = Mathf.Sign(cabEdge.x);
            if (arm.HingeAt.x * side <= 0f || CabClearance(index, point, chassis.right) == 0f) return 0f;
            Vector3 local = chassis.InverseTransformPoint(point), to = local - arm.HingeAt;
            float reach = new Vector2(arm.HeadOffset.y, arm.HeadOffset.z).magnitude, angle = (restAngle + WorkLift) * Mathf.Deg2Rad;
            var flat = new Vector3(to.x, 0f, to.z).normalized;
            Vector3 head = arm.HingeAt + flat * (reach * Mathf.Cos(angle)) + Vector3.up * (reach * Mathf.Sin(angle));
            // Where the laser leaves the cab: at its front, or earlier at its inner side.
            float leaves = (cabRoof.z - head.z) / Mathf.Max(.1f, local.z - head.z);
            if ((local.x - cabRoof.x) * side < 0f) leaves = Mathf.Min(leaves, (head.x - cabRoof.x) / (head.x - local.x));
            if (leaves <= 0f || leaves >= 1f) return 0f;
            return Mathf.Max(0f, head.y - (head.y - cabRoof.y) / leaves - local.y);
        }

        /// Turns the arm towards the point. True once the barrel points at it.
        internal bool Aim(int index, Vector3 point, float deltaTime)
        {
            var arm = arms[index];
            arm.AimedAt = Time.time;
            arm.Resting = false;
            Vector3 to = chassis.InverseTransformPoint(point) - arm.HingeAt;
            float flat = new Vector2(to.x, to.z).magnitude;
            float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float reach = new Vector2(arm.HeadOffset.y, arm.HeadOffset.z).magnitude, angle = (restAngle + WorkLift) * Mathf.Deg2Rad;
            float dip = Mathf.Atan2(reach * Mathf.Sin(angle) - to.y, Mathf.Max(.5f, flat - reach * Mathf.Cos(angle))) * Mathf.Rad2Deg;
            Move(arm, yaw, WorkLift, dip, deltaTime);
            return Vector3.Angle(arm.Barrel.forward, point - arm.Tip.position) < 2.5f;
        }

        private static void Move(Arm arm, float yaw, float lift, float dip, float deltaTime)
        {
            arm.Yaw = Mathf.MoveTowardsAngle(arm.Yaw, yaw, YawSpeed * deltaTime);
            arm.Lift = Mathf.MoveTowards(arm.Lift, lift, PitchSpeed * deltaTime);
            arm.Dip = Mathf.MoveTowards(arm.Dip, dip, PitchSpeed * deltaTime);
            var turn = Quaternion.AngleAxis(arm.Yaw, Vector3.up);
            var raised = turn * Quaternion.AngleAxis(-arm.Lift, Vector3.right);
            var dipped = turn * Quaternion.AngleAxis(arm.Dip, Vector3.right);
            Vector3 head = arm.HingeAt + raised * arm.HeadOffset;
            arm.Turntable.SetLocalPositionAndRotation(arm.TurntableAt, turn);
            arm.Hinge.SetLocalPositionAndRotation(arm.HingeAt, raised);
            arm.Head.SetLocalPositionAndRotation(head, dipped);
            arm.Barrel.SetLocalPositionAndRotation(head + dipped * arm.BarrelOffset, dipped);
            arm.Tip.SetLocalPositionAndRotation(head + dipped * arm.TipOffset, dipped);
        }

        private void LateUpdate()
        {
            foreach (var arm in arms)
            {
                if (arm.Resting || Time.time - arm.AimedAt < RestAfter) continue;
                Move(arm, 0f, 0f, 0f, Time.deltaTime);
                arm.Resting = Mathf.Abs(Mathf.DeltaAngle(arm.Yaw, 0f)) + arm.Lift + Mathf.Abs(arm.Dip) < .01f;
            }
        }
    }
}
