using System;
using Codetective.Presentation;
using UnityEngine;

namespace Codetective.Gameplay
{
    // Sampled over the room clip, before a drink takes the right hand. The
    // presence layer captures and restores every joint resolved here.
    internal sealed class VisitorPosture
    {
        private readonly VisitorManner manner;
        private readonly Transform hips, spine, neck;
        private readonly Side left, right;

        private sealed class Side
        {
            private readonly Transform thigh, knee, arm, elbow, hand, thumb;
            private readonly VisitorHandRest rest;
            // Finger chains on this mirrored rig both flex about positive local Z.
            private readonly struct Finger
            {
                private readonly Transform root, middle, tip;

                public Finger(Func<string, Transform> resolve, string name)
                {
                    root = resolve(name + "1");
                    middle = resolve(name + "2");
                    tip = resolve(name + "3");
                }

                public void Bend(float degrees, float weight)
                {
                    float bend = Mathf.Clamp(degrees, -6, 58);
                    float fold = Mathf.Max(0, bend - 9);
                    if (root != null) root.localRotation *= Quaternion.Euler(0, 0, bend * weight);
                    if (middle != null) middle.localRotation *= Quaternion.Euler(0, 0, fold * 1.08f * weight);
                    if (tip != null) tip.localRotation *= Quaternion.Euler(0, 0, fold * .55f * weight);
                }
            }

            private readonly Finger index, middle, ring, little;
            private readonly float sign;

            public Side(Func<string, Transform> resolve, string side, float sign, VisitorHandRest rest)
            {
                this.rest = rest;
                knee = resolve(side + "Leg");
                thumb = resolve(side + "HandThumb1");
                this.sign = sign;
                thigh = resolve(side + "UpLeg");
                arm = resolve(side + "Arm");
                elbow = resolve(side + "ForeArm");
                hand = resolve(side + "Hand");
                index = new Finger(resolve, side + "HandIndex");
                middle = new Finger(resolve, side + "HandMiddle");
                ring = new Finger(resolve, side + "HandRing");
                little = new Finger(resolve, side + "HandPinky");
            }

            public Transform Shoulder => arm;

            public void TurnKnee(Vector3 up, float angle)
            {
                if (thigh != null) thigh.rotation = Quaternion.AngleAxis(angle, up) * thigh.rotation;
            }

            public void Place(Transform hips, Vector3 wrist, Vector3 angles, float curl, float point,
                float weight, float lift, VisitorGift gift, Vector3 center, Quaternion tray)
            {
                if (arm == null || elbow == null || hand == null || weight <= 0) return;
                Quaternion upper = arm.localRotation, lower = elbow.localRotation, palm = hand.localRotation;
                Quaternion frame = hips.rotation;
                Vector3 shoulder = Quaternion.Inverse(frame) * (arm.position - hips.position);
                Vector3 fingers = Quaternion.Euler(angles) * Vector3.forward;
                // Keep the hand in front of the chest, over the lap and on
                // its own side of the midline, including between gesture keys.
                float inside = 1 - Mathf.InverseLerp(.20f, .36f, wrist.x * sign);
                float leaning = Mathf.InverseLerp(.43f, .33f, shoulder.y);
                float reclined = Mathf.InverseLerp(.085f, -.05f, shoulder.z);
                float high = Mathf.InverseLerp(.18f, .4f, wrist.y);
                float front = Mathf.Max((.365f - high * .045f) * inside, shoulder.z + .128f);
                wrist.z = Mathf.Max(wrist.z, front);
                wrist.y = Mathf.Max(wrist.y, .082f + .06f * leaning + .04f * reclined);
                float inward = Mathf.Max(0, -sign * fingers.x);
                float sleeve = reclined * Mathf.InverseLerp(.20f, .10f, shoulder.x * sign);
                float clearance = .116f + inward * .062f + .01f * leaning + .058f * sleeve;
                wrist.x = sign * Mathf.Max(wrist.x * sign, clearance);
                Vector3 target = hips.position + frame * wrist;
                fingers = frame * fingers;
                float brace = gift?.Brace ?? 0;
                float receive = (gift?.Reach ?? 0) * (sign > 0 ? brace : 1);
                float support = 0;
                bool onArmrest = rest.armrest.sqrMagnitude > 0;
                if (onArmrest || (thigh != null && knee != null && rest.height > 0))
                {
                    // Only active wrist tracks lift this hand. A change of posture,
                    // breathing or a gesture with the other arm keeps contact.
                    support = 1 - Mathf.Clamp01(lift);
                    Vector3 anchor = onArmrest ? hips.position + frame * rest.armrest :
                        Vector3.Lerp(thigh.position, knee.position, rest.alongThigh) + hips.up * rest.height +
                        hips.right * sign * .018f;
                    Vector3 relaxed = onArmrest ? hips.forward : (knee.position - thigh.position).normalized;
                    relaxed = (relaxed + hips.up * .24f).normalized;
                    target = Vector3.Lerp(target, anchor, support);
                    target += hips.up * (.12f * support * (1 - support));
                    fingers = Vector3.Lerp(fingers, relaxed, support).normalized;
                    curl = Mathf.Lerp(curl, 4, support);
                    point *= 1 - support;
                }
                if (receive > 0)
                {
                    Vector3 offer = new Vector3(sign * (.272f - .06f * gift.Draw), .215f + gift.Height,
                        Mathf.Max(.447f, shoulder.z + .37f) - .093f * gift.Draw);
                    Vector3 single = hips.position + frame * offer;
                    Vector3 paired = center + tray * (Vector3.right * (.106f * sign));
                    target = Vector3.Lerp(target, Vector3.Lerp(single, paired, brace), receive);
                    // Lift clear of the knees before crossing towards the middle.
                    target += hips.up * (.196f * receive * (1 - receive));
                    Vector3 singleAim = frame * new Vector3(-sign * .24f, .06f + gift.Draw * .12f, 1);
                    Vector3 pairedAim = tray * new Vector3(-sign * .263f, 0, 1);
                    fingers = Vector3.Lerp(fingers, Vector3.Lerp(singleAim, pairedAim, brace), receive).normalized;
                    point *= 1 - receive;
                }
                Vector3 outward = hips.right * sign;
                // On a narrow lap, swing the elbow round the jacket as the shoulder reclines.
                float narrow = Mathf.InverseLerp(.18f, .14f, Vector3.Dot(target - hips.position, outward));
                Vector3 tuck = onArmrest ? outward * .35f - hips.forward - hips.up * .64f :
                    outward * (1.22f + 1.35f * reclined * narrow) - hips.forward;
                // Turn the palm through the inside of the arc as the arm extends.
                // Blending opposite normals would lose the direction halfway through.
                Vector3 facing = -hips.up;
                if (receive > 0)
                {
                    float turn = gift.Pinch ? 119 : gift.Wide ? 175 : 161;
                    Quaternion axis = Quaternion.Slerp(frame, tray, brace);
                    float roll = -sign * Mathf.Lerp(turn, 156, brace) * receive;
                    facing = axis * (Quaternion.AngleAxis(roll, Vector3.forward) * -Vector3.up);
                    Vector3 under = tray * (Vector3.right * sign * .68f - Vector3.up);
                    tuck = Vector3.Lerp(tuck, Vector3.Lerp(outward * .46f - hips.up, under, brace), receive);
                }
                VisitorLimb.ReachArm(arm, elbow, hand, target, outward, hips.up, sign, fingers, 64 - sign * angles.z,
                    facing, tuck, Mathf.Max(support, receive));
                if (weight < 1)
                {
                    arm.localRotation = Quaternion.Slerp(upper, arm.localRotation, weight);
                    elbow.localRotation = Quaternion.Slerp(lower, elbow.localRotation, weight);
                    hand.localRotation = Quaternion.Slerp(palm, hand.localRotation, weight);
                }
                if (receive > 0 && thumb != null)
                    thumb.localRotation = Quaternion.Euler(gift.Thumb * (receive * weight)) * thumb.localRotation;
                float close = gift?.Close ?? 0;
                // Uncurl the helper fingers before the right wrist leaves the underside.
                if (sign > 0) close *= Mathf.SmoothStep(0, 1, (brace - .83f) / .17f);
                bool pinch = gift?.Pinch ?? false;
                float wrap = gift?.Wrap ?? 0;
                index.Bend(Mathf.Lerp(curl - point, close * (pinch ? 8 : 9 + 3 * brace + 9 * wrap), receive), weight);
                middle.Bend(Mathf.Lerp(curl, close * (pinch ? 8 : 9 + 3 * brace + 12 * wrap), receive), weight);
                ring.Bend(Mathf.Lerp(curl * 1.12f, close * (pinch ? 19 : 7 + 10 * brace + 14 * wrap), receive), weight);
                little.Bend(Mathf.Lerp(curl * 1.26f, close * (pinch ? 26 : 5 + 18 * brace + 15 * wrap), receive), weight);
            }
        }

        public VisitorPosture(VisitorManner manner, Func<string, Transform> resolve)
        {
            this.manner = manner;
            hips = resolve("Hips");
            spine = resolve("Spine");
            neck = resolve("Neck");
            left = new Side(resolve, "Left", -1, manner.leftRest);
            right = new Side(resolve, "Right", 1, manner.rightRest);
        }

        private static float Beat(float time, float middle, float width) =>
            Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(time - middle) / width);

        public void Apply(VisitorSpeech speech, float weight, float animation, float cup, VisitorGift gift, float sip,
            VisitorActing acting, bool responding)
        {
            if (!manner.customSeat || hips == null || spine == null || weight <= 0) return;
            var pose = new VisitorPose(manner);
            acting?.Compose(ref pose, animation * (1 - sip), responding);
            Vector3 torso = pose.torso, gaze = pose.gaze;
            Vector3 l = pose.leftWrist, r = pose.rightWrist;
            Vector3 lh = pose.leftHand, rh = pose.rightHand;
            float curl = pose.curl, point = pose.point;
            float t = speech.PhraseTime;
            // The opening phrase carries the gesture. Let the rest of a
            // thought breathe instead of repeating it at full size each time.
            float accent = speech.PhraseIndex == 0 ? 1 : speech.PhraseIndex % 2 == 0 ? .72f : .38f;
            float offering = gift?.Reach ?? 0;
            if (gift != null)
            {
                gaze.x += 13 * gift.Inspect * (1 - sip);
                gaze.y -= 8 * gift.Inspect * (1 - gift.Brace) * (1 - sip);
            }
            float active = animation * speech.Delivery * accent * (1 - offering) *
                (acting?.HabitWeight(responding) ?? 1);
            float lead = Beat(t, .55f, .52f) * active;
            float follow = Beat(t, 1.25f, .52f) * active;
            float side = speech.PhraseIndex % 2 == 0 ? 1 : -1;
            switch (manner.habit)
            {
                case SpeakingHabit.WeighOptions:
                    // Give each alternative a different hand.
                    float weigh = lead - follow;
                    gaze.z += weigh * 6;
                    l += new Vector3(-.08f, -.095f, .12f) * follow;
                    lh += new Vector3(32, -50, -68) * follow;
                    r += new Vector3(.02f, .10f, .042f) * lead;
                    rh += new Vector3(-26, -15, 68) * lead;
                    curl += 6 * active;
                    break;
                case SpeakingHabit.TickOffList:
                    float count = (Beat(t, .29f, .22f) + Beat(t, .66f, .22f) + Beat(t, 1.04f, .22f)) * active;
                    l += new Vector3(.01f, .045f, -.02f) * count;
                    lh.x += count * 14;
                    gaze.x += 6 * lead;
                    curl += 13 * active;
                    point += count * 24;
                    break;
                case SpeakingHabit.OpenPalm:
                    float explain = Beat(t, .78f, .73f) * active;
                    l += new Vector3(.034f, .15f, .065f) * explain;
                    lh += new Vector3(-28, 21, -146) * explain;
                    torso.x += 4 * explain;
                    gaze.x += 4 * follow;
                    break;
                case SpeakingHabit.SmoothCuff:
                    l += new Vector3(.063f, .013f, -.012f) * lead;
                    lh.y += 10 * lead;
                    gaze.x += 8 * lead;
                    gaze.z -= 3 * follow;
                    break;
                case SpeakingHabit.StudyListener:
                    gaze.y += side * 10 * Beat(t, .93f, .69f) * active;
                    gaze.x -= 3 * follow;
                    break;
                case SpeakingHabit.SweepAside:
                    l += new Vector3(-.104f, .105f, .035f) * lead;
                    lh += new Vector3(-32, -19, -43) * lead;
                    torso.z += 4 * lead;
                    gaze.z -= 6 * follow;
                    break;
                case SpeakingHabit.TapCount:
                    float tap = (Beat(t, .48f, .18f) + Beat(t, .86f, .18f)) * active;
                    lh.x += 8 * tap;
                    l.y -= .011f * tap;
                    point += 13 * active;
                    gaze.x += 3 * tap;
                    break;
                case SpeakingHabit.CheckWrist:
                    float check = Beat(t, .58f, .56f) * active;
                    l.y += .073f * check;
                    lh.z -= 27 * check;
                    gaze.x += 12 * check;
                    gaze.y -= 10 * check;
                    torso.y += 6 * follow;
                    break;
                case SpeakingHabit.TightenKnot:
                    float tug = Beat(t, .92f, .44f) * active;
                    l += new Vector3(.024f * lead - .071f * tug, .074f * lead + .05f * tug, 0);
                    r += new Vector3(-.027f * lead + .066f * tug, .092f * lead + .068f * tug, 0);
                    curl += 19 * (lead + tug);
                    gaze.z += 4 * tug;
                    break;
                case SpeakingHabit.WarmHands:
                    float rub = Mathf.Sin(t * 8) * (lead + follow);
                    l.z += .038f * rub;
                    r.z -= .038f * rub;
                    l.y += .042f * lead;
                    r.y += .042f * lead;
                    gaze.x += 5 * lead;
                    torso.x -= 3 * follow;
                    curl += 11 * active;
                    break;
            }

            // Keep combined leans in the seated rig's comfortable reach.
            torso.x = Mathf.Clamp(torso.x, -38, 20);
            torso.z = Mathf.Clamp(torso.z, -17, 17);
            // Swivel at the hip joints without changing the cushion contact or
            // lifting the shoes. Keep the head's original animated gaze.
            Quaternion frame = hips.rotation, inverse = Quaternion.Inverse(frame);
            Quaternion lean = frame * Quaternion.Euler(torso * weight) * inverse;
            spine.rotation = lean * spine.rotation;
            if (neck != null)
                neck.rotation = frame * Quaternion.Euler(gaze * weight) * inverse * Quaternion.Inverse(lean) * neck.rotation;
            left.TurnKnee(hips.up, manner.leftKnee * weight);
            right.TurnKnee(hips.up, manner.rightKnee * weight);

            // A cup occupies the right hand. Preserve one-handed gestures on
            // the left between sips, but release any pose resting on the right.
            bool paired = manner.habit == SpeakingHabit.TickOffList || manner.habit == SpeakingHabit.SmoothCuff ||
                manner.habit == SpeakingHabit.TightenKnot || manner.habit == SpeakingHabit.WarmHands;
            float reach = Mathf.Max(offering, paired ? cup : sip);
            if (reach > 0)
            {
                l = Vector3.Lerp(l, new Vector3(-.21f, .083f, .396f), reach);
                lh = Vector3.Lerp(lh, new Vector3(12, 8, -22), reach);
            }
            float leftLift = pose.leftLift, rightLift = pose.rightLift;
            float gesture = Mathf.Clamp01(lead + follow);
            switch (manner.habit)
            {
                case SpeakingHabit.WeighOptions:
                case SpeakingHabit.TightenKnot:
                case SpeakingHabit.WarmHands:
                    rightLift = Mathf.Max(rightLift, gesture);
                    leftLift = Mathf.Max(leftLift, gesture);
                    break;
                case SpeakingHabit.StudyListener:
                case SpeakingHabit.None:
                    break;
                default:
                    leftLift = Mathf.Max(leftLift, gesture);
                    break;
            }
            Vector3 center = default;
            Quaternion tray = frame;
            float brace = gift?.Brace ?? 0;
            if (brace > 0 && left.Shoulder != null && right.Shoulder != null)
            {
                Vector3 shoulders = right.Shoulder.position - left.Shoulder.position;
                Vector3 front = Vector3.Cross(shoulders, hips.up).normalized;
                center = (left.Shoulder.position + right.Shoulder.position) * .5f +
                    front * (.404f - .046f * gift.Draw) + hips.up * (-.23f + gift.Height);
                tray = Quaternion.LookRotation(front + hips.up * .085f, hips.up);
            }
            if (gift != null && left.Shoulder != null)
                gift.Aim(hips, left.Shoulder, center, tray);
            left.Place(hips, l, lh, curl, point, weight, leftLift * (1 - reach), gift, center, tray);
            // Hold the starting pose under the incoming drink until its reach takes over.
            float release = PresentationMotion.SmootherStep((cup - .65f) / .35f);
            right.Place(hips, r, rh, curl, 0, weight * (1 - release), rightLift * (1 - offering * brace),
                gift, center, tray);
        }
    }
}
