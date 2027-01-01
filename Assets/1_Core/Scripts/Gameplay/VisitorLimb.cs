using UnityEngine;

namespace Codetective.Gameplay
{
    internal static class VisitorLimb
    {
        public static void Reach(Transform start, Transform mid, Transform end, Vector3 target, Vector3 toward)
        {
            Vector3 origin = start.position;
            float a = Vector3.Distance(origin, mid.position), b = Vector3.Distance(mid.position, end.position);
            Vector3 axis = (target - origin).normalized;
            float d = Mathf.Clamp(Vector3.Distance(target, origin), Mathf.Abs(a - b) + .0001f, a + b - .0001f);
            float along = (a * a - b * b + d * d) / (2 * d);
            Vector3 pole = Vector3.ProjectOnPlane(toward, axis).normalized;
            Vector3 bend = axis * along + pole * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            Aim(start, mid, bend, 1);
            Aim(mid, end, target - mid.position, 1);
        }

        // The clinic rig runs along local +X on the right and -X on the left.
        // Build both links in one bend plane. Aiming each link independently
        // leaves its old twist in place when the elbow changes sides.
        public static void ReachArm(Transform arm, Transform elbow, Transform wrist,
            Vector3 target, Vector3 outward, Vector3 up, float sign, Vector3 fingers, float roll,
            Vector3 palm = default, Vector3 elbowHint = default, float alignment = 0)
        {
            Vector3 start = arm.position, offset = target - start;
            float a = Vector3.Distance(start, elbow.position), b = Vector3.Distance(elbow.position, wrist.position);
            if (a < .0001f || b < .0001f || offset.sqrMagnitude < .000001f) return;

            Vector3 axis = offset.normalized;
            // Keep the elbow off both singularities, even when a raised hand
            // approaches the shoulder or an authored target is out of reach.
            float reach = (a + b) * .925f;
            float d = Mathf.Clamp(offset.magnitude, Mathf.Sqrt(a * a + b * b - 1.45f * a * b), reach);
            float along = (a * a - b * b + d * d) / (2 * d);
            Vector3 forward = Vector3.Cross(outward * sign, up);
            float spread = Mathf.Lerp(1.05f, 2.2f, Mathf.InverseLerp(.84f, .98f, d / (a + b)));
            Vector3 hint = outward * spread - up - forward * .35f;
            hint = Vector3.Lerp(hint, elbowHint, alignment);
            Vector3 pole = Vector3.ProjectOnPlane(hint, axis);
            if (pole.sqrMagnitude < .0001f) pole = Vector3.ProjectOnPlane(-forward, axis);
            Vector3 upper = axis * along + pole.normalized * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            Vector3 lower = (axis * d - upper).normalized;
            Vector3 normal = Vector3.Cross(upper, lower).normalized;
            Vector3 x = Vector3.right * sign;
            Quaternion basis = Quaternion.LookRotation(Vector3.Cross(lower * sign, normal), normal);
            arm.rotation = Quaternion.LookRotation(Vector3.Cross(upper * sign, normal), normal)
                * Quaternion.FromToRotation(elbow.localPosition, x);

            // Turn palm-up through the forearm. Leave only a small amount of
            // roll at the wrist, and constrain its flexion relative to the arm.
            Vector3 direction = Vector3.RotateTowards(lower, fingers, 29 * Mathf.Deg2Rad, 0);
            Quaternion bend = Quaternion.FromToRotation(lower, direction);
            // On the mirrored rig the palm faces local +Y on the right and -Y on the left.
            if (alignment > 0)
            {
                palm = Vector3.ProjectOnPlane(palm * sign, direction);
                float flat = Vector3.SignedAngle(bend * normal, palm, direction * sign);
                roll = Mathf.Lerp(roll, flat, alignment);
            }
            roll = Mathf.Clamp(roll, -100, 100);
            elbow.rotation = Quaternion.AngleAxis(roll - Mathf.Clamp(roll * .22f, -17, 17), lower * sign) * basis
                * Quaternion.FromToRotation(wrist.localPosition, x);
            wrist.rotation = bend
                * Quaternion.AngleAxis(roll, lower * sign) * basis;
        }

        public static void Aim(Transform from, Transform to, Vector3 direction, float weight)
        {
            Quaternion aim = Quaternion.FromToRotation(to.position - from.position, direction);
            from.rotation = Quaternion.Slerp(Quaternion.identity, aim, weight) * from.rotation;
        }
    }
}
