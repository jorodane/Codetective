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
            foreach (Transform child in mug) child.localPosition -= center;
            mug.SetParent(rig.transform, true);
            radius = Mathf.Max(0.025f, Mathf.Min(bounds.extents.x, bounds.extents.z));
            halfHeight = Mathf.Max(0.025f, bounds.extents.y);
            if (head == null) mug.position = template.position;
        }

        public float Sip { get; private set; }

        public void Sample(float deltaTime, bool talking)
        {
            if (head == null) return;
            elapsed += deltaTime;
            Vector3 up = Vector3.up;
            Vector3 right = shoulder != null && left != null ? Vector3.ProjectOnPlane(shoulder.position - left.position, up).normalized : head.right;
            Vector3 forward = Vector3.Cross(right, up).normalized;
            // Stagger sips across a longer cycle rather than repeating on every line.
            float cycle = Mathf.Repeat(elapsed, 41);
            float phase = cycle < 12 ? cycle : cycle < 29 ? cycle - 12 : cycle - 29;
            float sip = Mathf.SmoothStep(0, 1, (phase - 0.8f) / 1.05f) * Mathf.SmoothStep(0, 1, (3.8f - phase) / 1.2f);
            sip *= PresentationMotion.Strength;
            // Finish lowering the mug before standing, even if the player
            // advanced past a line while the cup was still at the mouth.
            if (!talking) sip = Mathf.MoveTowards(Sip, 0, deltaTime * 1.8f);
            if (joints.Count == 0 || PresentationMotion.Strength <= 0) sip = 0;
            Sip = sip;
            float tip = Mathf.SmoothStep(0, 1, (phase - 1.48f) / .63f) * Mathf.SmoothStep(0, 1, (3 - phase) / .57f);
            Quaternion tilt = Quaternion.AngleAxis(-(6 + 20 * tip) * sip, right);
            Vector3 rest = head.position + forward * 0.25f + right * 0.12f - up * 0.19f;
            Vector3 lip = head.position + head.forward * .113f - head.up * .003f;
            Vector3 center = Vector3.Lerp(rest, lip - tilt * (up * halfHeight - forward * radius), sip);
            mug.SetPositionAndRotation(center, tilt * Quaternion.LookRotation(forward, up));
            if (joints.Count == 0) return;
            for (int i = 0; i < joints.Count; i++) original[i] = joints[i].localRotation;
            posed = true;
            // As the cup comes up, support it from below. A wrist fixed behind
            // the mug would run into the cheek and bend back over the forearm.
            Vector3 fingers = (forward * (.74f - .59f * sip) + up * (.65f + .35f * sip) - right * .14f).normalized;
            Vector3 grip = right * (radius + .056f) + forward * (.076f * sip - .039f) - up * (.061f + .028f * sip);
            VisitorLimb.ReachArm(shoulder, elbow, wrist, center + grip, right, up, 1, fingers, 0);
            if (thumb != null && thumbTip != null)
            {
                Vector3 handle = wrist.position - grip + tilt * (right * (radius + .016f) - forward * .018f);
                Vector3 alongHandle = handle - thumb.position;
                thumb.rotation = Quaternion.FromToRotation(thumbTip.position - thumb.position, alongHandle) * thumb.rotation;
            }
            for (int i = 3; i < joints.Count; i++)
                if (joints[i] != thumb)
                    joints[i].localRotation *= Quaternion.AngleAxis(joints[i].name.EndsWith("1") ? 16 : 26, Vector3.forward);
            float ease = PresentationMotion.Enabled ? PresentationMotion.Ease(elapsed / .32f) : 1;
            for (int i = 0; ease < 1 && i < joints.Count; i++)
                joints[i].localRotation = Quaternion.Slerp(original[i], joints[i].localRotation, ease);
            mug.position = wrist.position - grip;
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
