using System.Collections.Generic;
using Codetective.Presentation;
using Codetective.Operations;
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

        private sealed class FaceChannel
        {
            public SkinnedMeshRenderer skin;
            public int index;
            public string name;
            public float authored;
        }

        private readonly List<Joint> joints = new List<Joint>();
        private readonly List<FaceChannel> face = new List<FaceChannel>();
        private readonly VisitorSpeech speech = new VisitorSpeech();
        private readonly Joint forearm, palm;
        private readonly Joint spine, chest, neck, head, index, middle, leftEye, rightEye;
        private readonly float phase, speed;
        private float elapsed, blend = 1, reaction = 2;
        private bool applied, sampled, accepting;
        private Transform gift;
        private Vector3 origin;
        private Quaternion initialRotation;

        public VisitorPresence(GameObject rig, GameObject appearance, string profile, float tempo)
        {
            // Stable per visitor. Presentation does not use the story's random stream.
            int seed = 1;
            foreach (char c in profile ?? "") seed = (seed * 31 + c) % 997;
            phase = seed * .047f;
            speed = Mathf.Clamp(tempo, .7f, 1.3f);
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
            forearm = Add(HumanBodyBones.LeftLowerArm, "LeftForeArm");
            Add(HumanBodyBones.RightLowerArm, "RightForeArm");
            Add(HumanBodyBones.RightHand, "RightHand");
            palm = Add(HumanBodyBones.LeftHand, "LeftHand");
            Hand = palm?.bone;
            index = Add(HumanBodyBones.LeftIndexProximal, "LeftHandIndex1");
            middle = Add(HumanBodyBones.LeftMiddleProximal, "LeftHandMiddle1");
            foreach (var skin in appearance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh mesh = skin.sharedMesh;
                if (!skin.enabled || mesh == null) continue;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string name = mesh.GetBlendShapeName(i).ToLowerInvariant();
                    name = name.Substring(name.LastIndexOf('.') + 1);
                    if (name.Contains("blink") && !name.Contains("brow")) name = "blink";
                    switch (name)
                    {
                        case "blink": case "clinicspeak": case "lips_size": case "mouth_width":
                        case "mouthcorners_height": case "brows_angle": case "brows_height": case "eyes_size":
                            face.Add(new FaceChannel { skin = skin, index = i, name = name });
                            break;
                    }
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

        public void Sample(float delta, bool changed, ConsultationLine line, float sip)
        {
            if (!PresentationMotion.Enabled) { ReleaseGift(); sampled = false; reaction = 2; return; }
            delta = Mathf.Max(0, delta);
            if (changed || !sampled) speech.Begin(line);
            speech.Tick(delta * speed, sip);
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
            float idle = amount * (!string.IsNullOrWhiteSpace(line?.motionId) ? .3f : 1);
            float breath = Mathf.Sin(elapsed * 1.55f + phase) * idle;
            float glance = Mathf.SmoothStep(0, 1, (Mathf.Sin(elapsed * .87f + phase) - .64f) * 3)
                * Mathf.Sin(elapsed * .36f + phase) * idle;
            float nod = PresentationMotion.Pulse(Mathf.Clamp01((reaction - .08f) / .72f)) * amount;
            float shake = accepting ? 0 : nod * Mathf.Sin(reaction * 14) * 5;
            float look = accepting ? 8 * nod : 2 * nod;
            float beat = speech.Emphasis * idle;
            float mood = speech.Expression * idle;
            float tilt = 0, down = 0;
            switch (speech.Emotion)
            {
                case ConsultationEmotion.Curious: tilt = 6 * mood; down = -3 * mood; break;
                case ConsultationEmotion.Worried: tilt = -4 * mood; down = 4 * mood; break;
                case ConsultationEmotion.Pensive: glance -= 1.4f * mood; down = 6 * mood; break;
                case ConsultationEmotion.Firm: down = 2 * mood; break;
                case ConsultationEmotion.Warm: down = 3 * beat; break;
            }
            if (gift == null && forearm?.bone != null && Hand != null)
            {
                // Raise the free hand away from the knee without overriding authored hand poses.
                Vector3 span = Hand.position - forearm.bone.position;
                Quaternion lift = Quaternion.FromToRotation(span, span + Vector3.up * (.078f * beat));
                forearm.bone.rotation = lift * forearm.bone.rotation;
                Turn(palm, -8 * beat, 5 * beat);
            }
            Turn(spine, .38f * breath + nod * 1.6f + .9f * beat, 0);
            Turn(chest, .46f * breath, 0);
            Turn(neck, -.54f * breath + look * .3f, glance * 1.8f);
            Turn(head, -.22f * breath + look + down + 2 * beat - 6 * sip, glance * 3 + shake);
            if (head?.bone != null) head.bone.localRotation *= Quaternion.Euler(0, 0, tilt);
            Turn(leftEye, look * .4f, glance * 4);
            Turn(rightEye, look * .4f, glance * 4);
            float curl = idle * Mathf.Pow(Mathf.Max(0, Mathf.Sin(elapsed * 1.09f + phase)), 8);
            if (index?.bone != null) index.bone.localRotation *= Quaternion.Euler(0, 0, -4 * curl - 11 * nod);
            if (middle?.bone != null) middle.bone.localRotation *= Quaternion.Euler(0, 0, -2 * curl - 10 * nod);
            float blink = Mathf.Repeat(elapsed + phase + .28f * Mathf.Sin(elapsed * .67f), 4.3f);
            float closed = PresentationMotion.Pulse(Mathf.Clamp01(blink / .16f)) * amount;
            float warmth = accepting ? nod : 0;
            foreach (var channel in face)
            {
                if (channel.skin == null) continue;
                channel.authored = channel.skin.GetBlendShapeWeight(channel.index);
                float weight = channel.name == "blink" ? Mathf.Lerp(channel.authored, 100, closed) :
                    channel.authored + VisitorSpeech.Offset(channel.name,
                        warmth > .1f ? ConsultationEmotion.Warm : speech.Emotion,
                        Mathf.Max(speech.Expression * amount, warmth), speech.Mouth * amount);
                channel.skin.SetBlendShapeWeight(channel.index, weight);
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
            foreach (var channel in face)
                if (channel.skin != null) channel.skin.SetBlendShapeWeight(channel.index, channel.authored);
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
