using UnityEngine;

namespace Codetective.Gameplay
{
    // Compose in hip space, then solve each limb once. Missing wrist tracks
    // inherit the underlying pose, including on the two ends of an action.
    internal struct VisitorPose
    {
        public Vector3 torso, gaze, leftWrist, rightWrist, leftHand, rightHand;
        public float curl, point, leftLift, rightLift;

        public VisitorPose(VisitorManner manner)
        {
            torso = manner.torso;
            gaze = manner.gaze;
            leftWrist = manner.leftWrist;
            rightWrist = manner.rightWrist;
            leftHand = manner.leftHand;
            rightHand = manner.rightHand;
            curl = 9;
            point = leftLift = rightLift = 0;
        }

        private void Add(VisitorGestureKey key, float weight, in VisitorPose basis, bool gesture = true)
        {
            torso += key.torso * weight;
            gaze += key.gaze * weight;
            curl += key.curl * weight;
            point += key.point * weight;
            if (key.leftWrist.sqrMagnitude > 0)
            {
                if (gesture) leftLift = Mathf.Clamp01(leftLift + weight);
                leftWrist += (key.leftWrist - basis.leftWrist) * weight;
                leftHand += (key.leftHand - basis.leftHand) * weight;
            }
            if (key.rightWrist.sqrMagnitude > 0)
            {
                if (gesture) rightLift = Mathf.Clamp01(rightLift + weight);
                rightWrist += (key.rightWrist - basis.rightWrist) * weight;
                rightHand += (key.rightHand - basis.rightHand) * weight;
            }
        }

        public void Seat(VisitorGesture action, float weight)
        {
            if (action == null || !action.HasPose || weight <= 0) return;
            var basis = this;
            Add(action.keys[0], weight, basis, false);
        }

        public void Layer(VisitorGesture action, float time, float weight)
        {
            if (action == null || !action.HasPose || weight <= 0 || time <= 0 || time >= action.duration) return;
            var basis = this;
            var keys = action.keys;
            int i = 0;
            while (i < keys.Length && keys[i].time < time) i++;
            float start = i == 0 ? 0 : keys[i - 1].time;
            float end = i == keys.Length ? action.duration : keys[i].time;
            float t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, time));
            weight = Mathf.Clamp01(weight);
            if (i > 0) Add(keys[i - 1], (1 - t) * weight, basis);
            if (i < keys.Length) Add(keys[i], t * weight, basis);
        }
    }
}
