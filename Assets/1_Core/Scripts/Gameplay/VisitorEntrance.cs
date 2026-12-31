using System.Collections.Generic;
using UnityEngine;

namespace Codetective.Gameplay
{
    // All distances are relative to the authored seat and the two ankle contacts.
    // The shared rig stays parented to the room, so clothing and props follow it.
    internal sealed class VisitorEntrance
    {
        private readonly struct Rest
        {
            private readonly Transform joint;
            private readonly Quaternion rotation;
            public Rest(Transform bone) { joint = bone; rotation = bone.localRotation; }
            public void Apply() { if (joint != null) joint.localRotation = rotation; }
        }

        private sealed class Side
        {
            public Transform thigh, knee, ankle, toe, arm, elbow, wrist;
            public Vector3 contact;
            public Quaternion footRotation;
            public float reach;
            private Vector3 restingKnee, restingElbow;

            public bool Capture(Transform[] bones, string side, List<Rest> rest)
            {
                Transform Find(string suffix)
                {
                    foreach (var joint in bones)
                        if (joint.name == side + suffix) return joint;
                    return null;
                }
                thigh = Find("UpLeg"); knee = Find("Leg"); ankle = Find("Foot"); toe = Find("ToeBase");
                arm = Find("Arm"); elbow = Find("ForeArm"); wrist = Find("Hand");
                if (thigh == null || knee == null || ankle == null || toe == null ||
                    arm == null || elbow == null || wrist == null) return false;
                foreach (var bone in new[] { thigh, knee, ankle, arm, elbow }) rest.Add(new Rest(bone));
                contact = ankle.position;
                restingKnee = knee.position - thigh.position;
                restingElbow = elbow.position - arm.position;
                reach = Vector3.Distance(thigh.position, knee.position) + Vector3.Distance(knee.position, contact);
                Vector3 span = toe.position - contact;
                Vector3 flat = Vector3.ProjectOnPlane(span, Vector3.up).normalized;
                footRotation = Quaternion.FromToRotation(span, flat - .55f * Vector3.up) * ankle.rotation;
                return true;
            }

            public float ExcessHeight(Vector3 target)
            {
                Vector3 distance = thigh.position - target;
                Vector3 flat = Vector3.ProjectOnPlane(distance, Vector3.up);
                return distance.y - Mathf.Sqrt(Mathf.Max(0, reach * reach - flat.sqrMagnitude - .003f));
            }

            public void Plant(Vector3 target, Quaternion turn, Vector3 forward, float weight, float sign)
            {
                // Solve the knee toward the toes while the foot stays on its planted mark.
                Vector3 outwards = forward + Vector3.Cross(forward, Vector3.up) * (.16f * sign);
                Quaternion seated = ankle.rotation;
                Reach(thigh, knee, ankle, target, Vector3.Lerp(restingKnee, outwards, weight));
                ankle.rotation = Quaternion.Slerp(seated, turn * footRotation, weight);
            }

            public void Swing(Vector3 forward, float step, float weight, float sign, float brace)
            {
                Vector3 outside = Vector3.Cross(forward, Vector3.up) * sign;
                Aim(arm, elbow, Vector3.down + forward * step + outside * .24f, weight);
                Aim(elbow, wrist, Vector3.down + forward * (.27f + step) + outside * .04f, weight);
                if (brace <= 0) return;
                // Bring the wrists above the knees as the torso folds.
                Vector3 goal = knee.position + Vector3.up * .153f + forward * .038f + outside * .024f;
                Reach(arm, elbow, wrist, Vector3.Lerp(wrist.position, goal, brace),
                    Vector3.Lerp(elbow.position - arm.position, restingElbow + outside * .08f, brace));
            }

            private static void Reach(Transform start, Transform mid, Transform end, Vector3 target, Vector3 toward)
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

            private static void Aim(Transform from, Transform to, Vector3 direction, float weight)
            {
                Quaternion aim = Quaternion.FromToRotation(to.position - from.position, direction);
                from.rotation = Quaternion.Slerp(Quaternion.identity, aim, weight) * from.rotation;
            }
        }

        private readonly List<Rest> rest = new List<Rest>();
        private readonly Side left = new Side(), right = new Side();
        private readonly Transform hips, spine, chest, neck, head;
        private readonly Vector3 seat, forward, aisle, stand;
        public bool Ready { get; }

        public VisitorEntrance(Transform root)
        {
            hips = root.Find("Hips");
            spine = hips?.Find("Spine");
            chest = spine?.Find("Spine1");
            neck = chest?.Find("Neck");
            head = neck?.Find("Head");
            var bones = root.GetComponentsInChildren<Transform>(true);
            if (head == null || !left.Capture(bones, "Left", rest) || !right.Capture(bones, "Right", rest)) return;
            foreach (var bone in new[] { hips, spine, chest, neck, head }) rest.Add(new Rest(bone));
            seat = hips.localPosition;
            forward = Vector3.ProjectOnPlane(hips.forward, Vector3.up).normalized;
            aisle = Vector3.Cross(forward, Vector3.up);
            stand = (left.contact + right.contact) * .5f - forward * .04f;
            Ready = true;
        }

        private static float Ramp(float t, float start, float end) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, t));

        public void Restore()
        {
            if (!Ready || hips == null) return;
            hips.localPosition = seat;
            foreach (var bone in rest) bone.Apply();
        }

        // t = 0 at the aisle, 1 at the original cushion contact. Reverse time
        // on departure, but turn toward the exit and lead with the gaze.
        public void Sample(float t, bool entering)
        {
            Restore();
            if (!Ready || t >= 1) return;
            float travel = 1 - Mathf.Clamp01(t / .55f);
            float rise = 1 - Ramp(t, .59f, .96f);
            float plant = 1 - Ramp(t, .77f, 1);
            float turn = entering ? 90 : -90;
            float first = Ramp(travel, 0, .25f), second = Ramp(travel, .18f, .5f);
            float third = Ramp(travel, .46f, .76f), last = Ramp(travel, .71f, 1);
            Quaternion yaw = Quaternion.AngleAxis(turn * Ramp(travel, .03f, .43f), Vector3.up);
            Vector3 facing = yaw * forward;

            // Round the armrest in front of the curtains. Each foot stays on
            // its own footprint while the other one steps through.
            Vector3 Foot(Vector3 contact, float sign, float step, float next, float distance)
            {
                Vector3 mark = stand + aisle * distance + forward * (.4f + .13f * next);
                mark += Quaternion.AngleAxis(turn, Vector3.up) * aisle * (sign * .095f);
                Vector3 pos = Vector3.Lerp(contact, mark, step);
                pos.y = contact.y + .065f * 4 * (step * (1 - step) + next * (1 - next));
                return pos;
            }
            Vector3 a = Foot(left.contact, 1, first, third, .29f + .72f * third);
            Vector3 b = Foot(right.contact, -1, second, last, .65f + .7f * last);
            Vector3 center = stand + aisle * (1.18f * travel) + forward * (.4f * Ramp(travel, 0, .48f) + .13f * third);
            float swing = Mathf.Sin(travel * Mathf.PI * 4);
            center += Vector3.Cross(facing, Vector3.up) * (.023f * swing);
            center.y += Mathf.Min(left.reach, right.reach) - .036f - .026f * swing * swing;
            Vector3 seated = hips.position;
            Vector3 position = Vector3.Lerp(seated, center, Mathf.Pow(rise, .7f));
            position.y = Mathf.Lerp(seated.y, center.y, rise);
            hips.position = position;
            hips.rotation = yaw * hips.rotation;
            float drop = Mathf.Max(left.ExcessHeight(a), right.ExcessHeight(b));
            if (drop > 0) hips.position += Vector3.down * drop;
            left.Plant(a, Quaternion.AngleAxis(turn * first, Vector3.up), facing, plant, 1);
            right.Plant(b, Quaternion.AngleAxis(turn * second, Vector3.up), facing, plant, -1);

            // Fold the torso before the pelvis reaches the cushion. The authored
            // seated lean and both hand rests are restored exactly at the end.
            float upright = 1 - Ramp(t, .54f, .83f);
            spine.localRotation *= Quaternion.Euler(-10 * upright, 0, 0);
            chest.localRotation *= Quaternion.Euler(-29 * upright, 0, 1.6f * swing);
            neck.localRotation *= Quaternion.Euler(41 * upright, 0, 0);
            float glance = Ramp(travel, 0, .34f) * (1 - Ramp(travel, .34f, .72f));
            head.localRotation *= Quaternion.Euler(7 * Mathf.Sin(rise * Mathf.PI), -18 * glance, 0);
            float stride = .34f * Mathf.Sin((travel - .11f) * Mathf.PI * 4) * Ramp(travel, 0, .18f);
            float brace = Ramp(t, .63f, .76f) * (1 - Ramp(t, .9f, 1));
            left.Swing(facing, stride, rise, 1, brace);
            right.Swing(facing, -stride, rise, -1, brace);
        }
    }
}
