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
        private readonly VisitorSpeech dialogue = new VisitorSpeech(), response = new VisitorSpeech();
        private readonly VisitorPosture posture;
        private readonly VisitorActing acting;
        private ConsultationMotionAsset clip;
        private bool customMotion, reacting;
        private float seat, cup, responseRemaining;
        private readonly Joint forearm, palm;
        private readonly Joint spine, chest, neck, head, index, middle, leftEye, rightEye;
        private readonly float phase, speed;
        private float elapsed, blend = 1, reaction = 2;
        private bool applied, sampled, accepting;
        private const float ReachTime = .54f, StowStart = 1.05f, StowTime = .22f, ReturnTime = .53f;
        private const float ReturnStart = StowStart + StowTime;
        private Transform gift;
        private readonly float palmDepth;
        private float giftOffset;
        private Vector3 origin, giftBase;
        private Quaternion initialRotation, giftFacing;

        public VisitorPresence(GameObject rig, GameObject appearance, string profile, float tempo, VisitorManner manner, bool arriving)
        {
            // Stable per visitor. Presentation does not use the story's random stream.
            int seed = 1;
            foreach (char c in profile ?? "") seed = (seed * 31 + c) % 997;
            phase = seed * .047f;
            speed = Mathf.Clamp(tempo, .7f, 1.3f);
            seat = arriving ? 0 : 1;
            palmDepth = manner.palmDepth > 0 ? manner.palmDepth : .025f;
            dialogue.SentencePause = response.SentencePause = manner.sentencePause;
            Joint Add(HumanBodyBones kind, string name) => Track(ProfileModelUtility.Bone(rig, kind, name));
            Joint Track(Transform bone)
            {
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
            if (manner.customSeat)
            {
                if (manner.routine?.library != null) acting = new VisitorActing(manner.routine);
                var bones = rig.GetComponentsInChildren<Transform>(true);
                posture = new VisitorPosture(manner, name => Track(System.Array.Find(bones, b => b.name == name))?.bone);
            }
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

        public void StartVisit(int earlierVisits, int heardLines) => acting?.StartVisit(earlierVisits, heardLines);

        public void Respond(bool accept, Transform prop, Vector3 start, string reply, float duration, bool coffee)
        {
            ReleaseGift();
            accepting = accept;
            acting?.Respond(accept, coffee);
            reaction = 0;
            response.Begin(new ConsultationLine { sentence = reply, emotion = accept ? ConsultationEmotion.Warm : ConsultationEmotion.Curious });
            responseRemaining = string.IsNullOrEmpty(reply) ? 0 : duration;
            gift = prop;
            origin = start;
            if (gift == null) return;
            initialRotation = gift.rotation;
            // CopyVisual is an unparented, mesh-only copy in placement space.
            // Measure it once, before animating, including off-centre pivots.
            gift.rotation = Quaternion.identity;
            Bounds bounds = default;
            foreach (var part in gift.GetComponentsInChildren<MeshRenderer>())
            {
                if (bounds.size == Vector3.zero) bounds = part.bounds;
                else bounds.Encapsulate(part.bounds);
            }
            gift.rotation = initialRotation;
            giftBase = bounds.size == Vector3.zero ? Vector3.zero :
                new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) - gift.position;
            // Lay the long edge along the fingers and support its near end on the heel of the hand.
            giftOffset = Mathf.Clamp(Mathf.Max(bounds.size.x, bounds.size.z) * .5f - .012f, .04f, .09f);
            giftFacing = Quaternion.Euler(0, bounds.size.x > bounds.size.z ? 90 : 180, 0);
        }

        // Keep relative head turns and room tracks. A clip explicitly posing
        // the visitor's body takes ownership until it releases the rig.
        private static bool PosesBody(ConsultationMotionAsset motion)
        {
            if (motion == null || motion.curves == null) return false;
            foreach (var curve in motion.curves)
            {
                string path = curve?.path;
                if (path == null || !path.StartsWith("VisitorRig/")) continue;
                if (!motion.relativeEuler || !(path.EndsWith("/Head") || path.EndsWith("/Neck"))) return true;
            }
            return false;
        }

        public void Sample(float delta, bool changed, ConsultationLine line, float sip, bool holdingCup,
            bool leaving, ConsultationMotionAsset motion)
        {
            bool moving = PresentationMotion.Enabled;
            if (!moving)
            {
                ReleaseGift();
                reaction = 2;
                responseRemaining = 0;
                if (posture == null) { sampled = false; return; }
            }
            delta = Mathf.Max(0, delta);
            if (changed || !sampled)
            {
                dialogue.Begin(line);
                acting?.Begin(line);
                responseRemaining = 0;
            }
            bool previousReaction = reacting;
            reacting = responseRemaining > 0;
            var speech = reacting ? response : dialogue;
            if (reacting) responseRemaining -= delta;
            speech.Tick(delta * speed, sip);
            if (moving && line != null) acting?.Tick(speech, delta * speed * (1 - sip), reacting);
            elapsed += delta * speed;
            reaction += delta;
            bool clipChanged = motion != clip;
            if (clipChanged)
            {
                clip = motion;
                customMotion = PosesBody(motion);
            }
            if (sampled && (changed || clipChanged || previousReaction != reacting))
            {
                blend = 0;
                foreach (var joint in joints) joint.from = joint.previous;
            }
            blend = PresentationMotion.Advance(blend, .18f, delta);
            float amount = moving ? PresentationMotion.Strength : 0;
            foreach (var joint in joints)
                if (joint.bone != null) joint.authored = joint.bone.localRotation;

            // The seated silhouette belongs to the character even at zero motion.
            float target = leaving ? 0 : 1;
            seat = moving ? Mathf.MoveTowards(seat, target, delta / .46f) : target;
            float grip = holdingCup ? 1 : 0;
            cup = moving ? Mathf.MoveTowards(cup, grip, delta / .32f) : grip;
            float offering = gift == null ? 0 : PresentationMotion.Ease(reaction / ReachTime) *
                (1 - PresentationMotion.Ease((reaction - ReturnStart) / ReturnTime));
            // Restrained secondary motion while an authored gesture owns the pose.
            float idle = amount * (!string.IsNullOrWhiteSpace(line?.motionId) ? .3f : 1);
            float breath = Mathf.Sin(elapsed * 1.55f + phase) * idle;
            float glance = Mathf.SmoothStep(0, 1, (Mathf.Sin(elapsed * .87f + phase) - .64f) * 3)
                * Mathf.Sin(elapsed * .36f + phase) * idle;
            float nod = PresentationMotion.Pulse(Mathf.Clamp01((reaction - .08f) / .72f)) * amount;
            float shake = accepting ? 0 : nod * Mathf.Sin(reaction * 14) * 5;
            float look = accepting ? 8 * nod : 2 * nod;
            float beat = speech.Emphasis * idle * (posture == null ? 1 : .42f);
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
            if (posture == null && !customMotion && gift == null && forearm?.bone != null && Hand != null)
            {
                // Raise the free hand away from the knee without overriding authored hand poses.
                Vector3 span = Hand.position - forearm.bone.position;
                Quaternion lift = Quaternion.FromToRotation(span, span + Vector3.up * (.078f * beat));
                forearm.bone.rotation = lift * forearm.bone.rotation;
                Turn(palm, -8 * beat, 5 * beat);
            }
            Turn(spine, .38f * breath + nod * 1.6f + .9f * beat, 0);
            Turn(chest, .46f * breath, 0);
            if (!customMotion)
                posture?.Apply(speech, PresentationMotion.Ease(seat), amount, PresentationMotion.Ease(cup), offering, sip,
                    acting, reacting);

            Turn(neck, -.54f * breath + look * .3f, glance * 1.8f);
            Turn(head, -.22f * breath + look + down + 2 * beat - 6 * sip, glance * 3 + shake);
            if (head?.bone != null) head.bone.localRotation *= Quaternion.Euler(0, 0, tilt);
            Turn(leftEye, look * .4f, glance * 4);
            Turn(rightEye, look * .4f, glance * 4);
            float curl = idle * Mathf.Pow(Mathf.Max(0, Mathf.Sin(elapsed * 1.09f + phase)), 8);
            if (index?.bone != null && gift == null) index.bone.localRotation *= Quaternion.Euler(0, 0, 4 * curl + 11 * nod);
            if (middle?.bone != null && gift == null) middle.bone.localRotation *= Quaternion.Euler(0, 0, 2 * curl + 10 * nod);
            // Blend from the last visible gesture, not from the unposed rig.
            foreach (var joint in joints)
            {
                if (joint.bone == null) continue;
                if (blend < 1 && moving)
                    joint.bone.localRotation = Quaternion.Slerp(joint.bone.localRotation, joint.from,
                        (1 - PresentationMotion.Ease(blend)) * amount);
                joint.previous = joint.bone.localRotation;
            }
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
                if (Hand == null || reaction >= ReturnStart + ReturnTime) ReleaseGift();
                else
                {
                    float t = PresentationMotion.Ease(reaction / ReachTime);
                    float lower = PresentationMotion.Ease((reaction - StowStart) / StowTime);
                    float scale = 1 - lower * lower;
                    // On the left hand -X runs along the fingers and -Y points
                    // out of the palm. Keep the underside seated as the prop recedes.
                    Quaternion facing = Quaternion.LookRotation(-Hand.right, -Hand.up) * giftFacing;
                    Vector3 palm = Hand.position - Hand.right * giftOffset - Hand.up * palmDepth - Hand.forward * .020f;
                    Vector3 gripPoint = palm - facing * (giftBase * scale);
                    gift.rotation = Quaternion.Slerp(initialRotation, facing, t);
                    gift.position = Vector3.Lerp(origin, gripPoint, t) + Vector3.up * (.075f * PresentationMotion.Pulse(t));
                    gift.localScale = Vector3.one * scale;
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
