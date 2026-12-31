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

        public static void Aim(Transform from, Transform to, Vector3 direction, float weight)
        {
            Quaternion aim = Quaternion.FromToRotation(to.position - from.position, direction);
            from.rotation = Quaternion.Slerp(Quaternion.identity, aim, weight) * from.rotation;
        }
    }
}
