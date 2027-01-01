using Codetective.Presentation;
using System.Collections.Generic;
using UnityEngine;

namespace Codetective.Gameplay
{
    // Temporary pose layer over the authored room animation. The body and head
    // keep their original motion while the right arm reaches for the rim.
    internal sealed class VisitorDrink
    {
        private readonly Transform head, shoulder, left, elbow, wrist, thumb, thumbTip, mug;
        private readonly List<Transform> joints = new List<Transform>();
        private readonly Quaternion[] original;
        private readonly float radius, halfHeight;
        private float elapsed;
        private bool posed;
        private readonly Vector3 fromSaucer;
        private Vector3? incoming;
        private Quaternion? arrival;
        private const float Contact = .76f;

        public VisitorDrink(GameObject rig, Transform template)
        {
            Transform Bone(HumanBodyBones type, string name) => ProfileModelUtility.Bone(rig, type, name);
            head = Bone(HumanBodyBones.Head, "Head");
            shoulder = Bone(HumanBodyBones.RightUpperArm, "RightArm");
            left = Bone(HumanBodyBones.LeftUpperArm, "LeftArm");
            elbow = Bone(HumanBodyBones.RightLowerArm, "RightForeArm");
            wrist = Bone(HumanBodyBones.RightHand, "RightHand");
            if (shoulder != null && elbow != null && wrist != null)
            {
                joints.Add(shoulder);
                joints.Add(elbow);
                joints.Add(wrist);
                thumb = Bone(HumanBodyBones.RightThumbProximal, "RightHandThumb1");
                thumbTip = Bone(HumanBodyBones.RightThumbDistal, "RightHandThumb3");
                if (thumb != null && thumbTip != null) joints.Add(thumb);
                foreach (Transform t in wrist.GetComponentsInChildren<Transform>())
                    if (t.name.StartsWith("RightHand") && t.name != "RightHand" && !t.name.Contains("Thumb") &&
                        (t.name.EndsWith("1") || t.name.EndsWith("2") || t.name.EndsWith("3"))) joints.Add(t);
            }
            original = new Quaternion[joints.Count];

            // Reuse the mug and its contents without cloning the saucer, holdable,
            // colliders or rigidbodies. Centre the pivot using the visible geometry.
            mug = new GameObject("VisitorMug").transform;
            Bounds bounds = default;
            Vector3? liquidCenter = null;
            foreach (var source in template.GetComponentsInChildren<MeshFilter>(true))
            {
                if (source.transform == template || source.name.StartsWith("Saucer_") || source.sharedMesh == null ||
                    !source.TryGetComponent(out MeshRenderer renderer)) continue;
                var part = new GameObject(source.name, typeof(MeshFilter), typeof(MeshRenderer));
                part.transform.SetParent(mug, false);
                part.transform.localPosition = Quaternion.Inverse(template.rotation) * (source.transform.position - template.position);
                part.transform.localRotation = Quaternion.Inverse(template.rotation) * source.transform.rotation;
                part.transform.localScale = source.transform.lossyScale;
                part.GetComponent<MeshFilter>().sharedMesh = source.sharedMesh;
                var copy = part.GetComponent<MeshRenderer>();
                copy.sharedMaterials = renderer.sharedMaterials;
                if (source.name.StartsWith("Tea_")) liquidCenter = copy.bounds.center;
                if (bounds.size == Vector3.zero) bounds = copy.bounds;
                else bounds.Encapsulate(copy.bounds);
            }
            // A protruding handle offsets the mesh bounds. Keep the rim centred on the mouth.
            Vector3 center = bounds.center;
            if (liquidCenter.HasValue) center = new Vector3(liquidCenter.Value.x, center.y, liquidCenter.Value.z);
            fromSaucer = center;
            foreach (Transform child in mug) child.localPosition -= center;
            mug.SetParent(rig.transform, true);
            radius = Mathf.Max(0.025f, Mathf.Min(bounds.extents.x, bounds.extents.z));
            halfHeight = Mathf.Max(0.025f, bounds.extents.y);
            if (head == null) mug.position = template.position;
        }

        public float Sip { get; private set; }
        public HandoffGlint Glint => incoming.HasValue
            ? new HandoffGlint(mug, Vector3.up * halfHeight, elapsed - Contact) : default;

        // A cup restored with a saved visit is already in the guest's hand.
        // Only an actual drop travels from the placement preview.
        public void Receive(Vector3 releasePoint)
        {
            incoming = releasePoint + fromSaucer;
            arrival = null;
        }

        public void Sample(float deltaTime, bool talking)
        {
            if (head == null) return;
            if (!PresentationMotion.Enabled) incoming = null;
            bool taking = incoming.HasValue;
            elapsed += Mathf.Max(0, deltaTime);
            float since = taking ? elapsed - Contact : elapsed;
            Vector3 up = Vector3.up;
            Vector3 right = shoulder != null && left != null ? Vector3.ProjectOnPlane(shoulder.position - left.position, up).normalized : head.right;
            Vector3 forward = Vector3.Cross(right, up).normalized;
            // Stagger sips across a longer cycle rather than repeating on every line.
            float cycle = Mathf.Repeat(Mathf.Max(0, since), 41);
            float phase = cycle < 12 ? cycle : cycle < 29 ? cycle - 12 : cycle - 29;
            float sip = PresentationMotion.SmootherStep((phase - .8f) / 1.12f) *
                PresentationMotion.SmootherStep((4 - phase) / 1.38f);
            sip *= PresentationMotion.Strength;
            // Finish lowering the mug before standing, even if the player
            // advanced past a line while the cup was still at the mouth.
            if (!talking) sip = Mathf.MoveTowards(Sip, 0, deltaTime * 1.8f);
            if (joints.Count == 0 || PresentationMotion.Strength <= 0) sip = 0;
            Sip = sip;
            float tip = Mathf.SmoothStep(0, 1, (phase - 1.48f) / .63f) * Mathf.SmoothStep(0, 1, (3 - phase) / .57f);
            Quaternion tilt = Quaternion.AngleAxis(-(6 + 20 * tip) * sip, right);
            // Let the elbow take the weight, then draw the cup in. During a sip
            // the hand clears the chest before the rim comes back to the lips.
            float load = taking ? PresentationMotion.SmootherStep(since / .16f) *
                (1 - PresentationMotion.SmootherStep((since - .16f) / .34f)) : 0;
            float reach = taking ? 1 - PresentationMotion.SmootherStep((since - .13f) / .64f) : 0;
            Vector3 rest = head.position + forward * (.25f + .036f * reach) +
                right * (.12f + .022f * reach) - up * (.19f + .028f * reach + .019f * load);
            Vector3 lip = head.position + head.forward * .113f - head.up * .003f;
            Vector3 center = Vector3.Lerp(rest, lip - tilt * (up * halfHeight - forward * radius), sip);
            center += (forward * .033f + right * .016f) * PresentationMotion.Pulse(sip);
            mug.SetPositionAndRotation(center, tilt * Quaternion.LookRotation(forward, up));
            if (joints.Count == 0) return;
            for (int i = 0; i < joints.Count; i++) original[i] = joints[i].localRotation;
            posed = true;
            // The thumb rests against the handle and the fingers wrap the far side.
            // Solve towards the rim, then attach the cup to the actual hand pose.
            Vector3 grip = new Vector3(radius + .053f, -.086f, -.002f);
            Vector3 fingers = new Vector3(-.36f, .74f, .57f).normalized;
            Vector3 palm = new Vector3(-.71f, .18f, -.68f);
            Quaternion handInCup = Quaternion.LookRotation(Vector3.Cross(fingers, palm), palm);
            Quaternion desired = mug.rotation * handInCup;
            Vector3 aim = desired * Vector3.right;
            // Approach from the handle side, with the fingers still open.
            float open = taking ? 1 - PresentationMotion.SmootherStep((since + .28f) / .28f) : 0;
            Vector3 clearance = right * (.102f * open);
            Vector3 target = center + mug.rotation * grip + clearance;
            VisitorLimb.ReachArm(shoulder, elbow, wrist, target, right, up, 1,
                aim, 0, desired * Vector3.up, right * .35f - aim, 1);
            float close = taking ? PresentationMotion.SmootherStep((since + .08f) / .20f) : 1;
            if (thumb != null && thumbTip != null)
            {
                Vector3 alongHandle = wrist.rotation * new Vector3(.894f, .272f, -.356f - .23f * (1 - close));
                thumb.rotation = Quaternion.FromToRotation(thumbTip.position - thumb.position, alongHandle) * thumb.rotation;
            }
            for (int i = 3; i < joints.Count; i++)
            {
                if (joints[i] == thumb) continue;
                string joint = joints[i].name;
                float curl = joint.Contains("Pinky") ? 33 : joint.Contains("Ring") ? 25 :
                    joint.Contains("Index") ? (joint.EndsWith("1") ? 17 : 29) : joint.EndsWith("1") ? 16 : 26;
                curl -= (1 - close) * 9;
                joints[i].localRotation *= Quaternion.AngleAxis(curl, Vector3.forward);
            }
            Quaternion held = wrist.rotation * Quaternion.Inverse(handInCup);
            Vector3 heldCenter = wrist.position - held * grip - clearance;
            float ease = taking ? PresentationMotion.SmootherStep(elapsed / (Contact - .12f)) : 1;
            for (int i = 0; ease < 1 && i < joints.Count; i++)
                joints[i].localRotation = Quaternion.Slerp(original[i], joints[i].localRotation, ease);
            if (since < 0)
            {
                float t = PresentationMotion.SmootherStep(elapsed / Contact);
                heldCenter = Vector3.Lerp(incoming.Value, heldCenter, t) +
                    (up * .041f - right * .045f) * PresentationMotion.Pulse(t);
                arrival ??= held;
                Quaternion turn = Quaternion.Slerp(Quaternion.identity, arrival.Value, ease);
                held = Quaternion.Slerp(turn, held, PresentationMotion.SmootherStep((since + .33f) / .33f));
            }
            mug.SetPositionAndRotation(heldCenter, held);
        }

        public void RestorePose()
        {
            if (!posed) return;
            for (int i = 0; i < joints.Count; i++)
                if (joints[i] != null) joints[i].localRotation = original[i];
            posed = false;
        }

        public void Clear()
        {
            RestorePose();
            if (mug == null) return;
            mug.gameObject.SetActive(false);
            ProfileModelUtility.Dispose(mug.gameObject);
        }
    }
}
