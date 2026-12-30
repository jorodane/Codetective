using System.Collections.Generic;
using Codetective.Presentation;
using UnityEngine;

namespace Codetective.Gameplay
{
    // Sample between the room clip and the cup IK. Always restore in reverse
    // order before the shared skeleton is sampled again or changes owner.
    internal sealed class VisitorPresence
    {
        private sealed class Joint
        {
            public Transform bone;
            public Quaternion authored, previous, from;
        }

        private sealed class Lid
        {
            public SkinnedMeshRenderer skin;
            public int index;
            public float authored;
        }

        private readonly List<Joint> joints = new List<Joint>();
        private readonly List<Lid> lids = new List<Lid>();
        private readonly Joint spine, chest, neck, head, index, middle, leftEye, rightEye;
        private readonly float phase, speed;
        private float elapsed, blend = 1, reaction = 2;
        private bool applied, sampled, accepting;
        private Transform gift;
        private Vector3 origin;
        private Quaternion initialRotation;

        public VisitorPresence(GameObject rig, GameObject appearance, string profile)
        {
            // Stable per visitor. Presentation does not use the story's random stream.
            int seed = 1;
            foreach (char c in profile ?? "") seed = (seed * 31 + c) % 997;
            phase = seed * .047f;
            speed = .88f + seed % 23 * .01f;
            Joint Add(HumanBodyBones kind, string name)
            {
                var bone = ProfileModelUtility.Bone(rig, kind, name);
                if (bone == null) return null;
                foreach (var joint in joints) if (joint.bone == bone) return joint;
                var added = new Joint { bone = bone };
                joints.Add(added);
                return added;
            }
            spine = Add(HumanBodyBones.Spine, "Spine");
            chest = Add(HumanBodyBones.Chest, "Spine1");
            neck = Add(HumanBodyBones.Neck, "Neck");
            head = Add(HumanBodyBones.Head, "Head");
            leftEye = Add(HumanBodyBones.LeftEye, "LeftEye");
            rightEye = Add(HumanBodyBones.RightEye, "RightEye");
            Add(HumanBodyBones.LeftUpperArm, "LeftArm");
            Add(HumanBodyBones.RightUpperArm, "RightArm");
            Add(HumanBodyBones.LeftLowerArm, "LeftForeArm");
            Add(HumanBodyBones.RightLowerArm, "RightForeArm");
            Add(HumanBodyBones.RightHand, "RightHand");
            Hand = Add(HumanBodyBones.LeftHand, "LeftHand")?.bone;
            index = Add(HumanBodyBones.LeftIndexProximal, "LeftHandIndex1");
            middle = Add(HumanBodyBones.LeftMiddleProximal, "LeftHandMiddle1");
            foreach (var skin in appearance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh mesh = skin.sharedMesh;
                if (mesh == null) continue;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string name = mesh.GetBlendShapeName(i).ToLowerInvariant();
                    if (name.Contains("blink") && !name.Contains("brow"))
                        lids.Add(new Lid { skin = skin, index = i });
                }
            }
        }

        public Transform Hand { get; }

        public void Respond(bool accept, Transform prop, Vector3 start)
        {
            ReleaseGift();
            accepting = accept;
            reaction = 0;
            gift = prop;
            origin = start;
            if (gift != null) initialRotation = gift.rotation;
        }

        public void Sample(float delta, bool changed, bool scripted)
        {
            if (!PresentationMotion.Enabled) { ReleaseGift(); sampled = false; reaction = 2; return; }
            delta = Mathf.Max(0, delta);
            elapsed += delta * speed;
            reaction += delta;
            if (sampled && changed)
            {
                blend = 0;
                foreach (var joint in joints) joint.from = joint.previous;
            }
            blend = PresentationMotion.Advance(blend, .18f, delta);
            float amount = PresentationMotion.Strength;
            foreach (var joint in joints)
            {
                if (joint.bone == null) continue;
                joint.authored = joint.bone.localRotation;
                joint.previous = blend >= 1 ? joint.authored : Quaternion.Slerp(joint.authored, joint.from,
                    (1 - PresentationMotion.Ease(blend)) * amount);
                joint.bone.localRotation = joint.previous;
            }

            // Restrained secondary motion while an authored gesture owns the pose.
            float idle = amount * (scripted ? .3f : 1);
            float breath = Mathf.Sin(elapsed * 1.55f + phase) * idle;
            float glance = Mathf.SmoothStep(0, 1, (Mathf.Sin(elapsed * .87f + phase) - .64f) * 3)
                * Mathf.Sin(elapsed * .36f + phase) * idle;
            float nod = PresentationMotion.Pulse(Mathf.Clamp01((reaction - .08f) / .72f)) * amount;
            float shake = accepting ? 0 : nod * Mathf.Sin(reaction * 14) * 5;
            float look = accepting ? 8 * nod : 2 * nod;
            Turn(spine, .38f * breath + nod * 1.6f, 0);
            Turn(chest, .46f * breath, 0);
            Turn(neck, -.54f * breath + look * .3f, glance * 1.8f);
            Turn(head, -.22f * breath + look, glance * 3 + shake);
            Turn(leftEye, look * .4f, glance * 4);
            Turn(rightEye, look * .4f, glance * 4);
            float curl = idle * Mathf.Pow(Mathf.Max(0, Mathf.Sin(elapsed * 1.09f + phase)), 8);
            if (index?.bone != null) index.bone.localRotation *= Quaternion.Euler(0, 0, -4 * curl - 11 * nod);
            if (middle?.bone != null) middle.bone.localRotation *= Quaternion.Euler(0, 0, -2 * curl - 10 * nod);
            float blink = Mathf.Repeat(elapsed + phase + .28f * Mathf.Sin(elapsed * .67f), 4.3f);
            float closed = PresentationMotion.Pulse(Mathf.Clamp01(blink / .16f)) * amount;
            foreach (var lid in lids)
            {
                if (lid.skin == null) continue;
                lid.authored = lid.skin.GetBlendShapeWeight(lid.index);
                if (closed > 0) lid.skin.SetBlendShapeWeight(lid.index, Mathf.Lerp(lid.authored, 100, closed));
            }
            if (gift != null)
            {
                if (Hand == null || reaction >= 1.3f) ReleaseGift();
                else
                {
                    float t = PresentationMotion.Ease(reaction / .34f);
                    float lower = PresentationMotion.Ease((reaction - .85f) / .45f);
                    gift.position = Vector3.Lerp(origin, Hand.position + Vector3.up * (.045f - lower * .09f), t)
                        + Vector3.up * (.055f * PresentationMotion.Pulse(t));
                    gift.rotation = Quaternion.AngleAxis(12 * t, Hand.right) * initialRotation;
                    gift.localScale = Vector3.one * (1 - lower * lower);
                }
            }
            applied = sampled = true;
        }

        private static void Turn(Joint joint, float pitch, float yaw)
        {
            if (joint?.bone != null) joint.bone.localRotation *= Quaternion.Euler(pitch, yaw, 0);
        }

        public void Restore()
        {
            if (!applied) return;
            foreach (var joint in joints)
                if (joint.bone != null) joint.bone.localRotation = joint.authored;
            foreach (var lid in lids)
                if (lid.skin != null) lid.skin.SetBlendShapeWeight(lid.index, lid.authored);
            applied = false;
        }

        public void ReleaseGift()
        {
            if (gift == null) return;
            gift.gameObject.SetActive(false);
            ProfileModelUtility.Dispose(gift.gameObject);
            gift = null;
        }
    }
}
