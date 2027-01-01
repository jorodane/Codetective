#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using Codetective.Gameplay;
using Codetective.Interaction;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Codetective.Terminal.Tests.UI
{
    public sealed class ConsultationMotionPresentationTests
    {
        private static Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(name)).First(type => type != null);
        private static object Call(object target, string method, params object[] args) => target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method && candidate.GetParameters().Length == args.Length).Invoke(target, args);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        private static Transform Child(Transform parent, string name)
        { var child = new GameObject(name).transform; child.SetParent(parent, false); return child; }
        private static ConsultationMotionCurve Track(string path, ConsultationMotionChannel channel, float from, float to) =>
            new ConsultationMotionCurve { path = path, channel = channel, curve = AnimationCurve.Linear(0, from, 1, to) };
        private static ConsultationMotionAsset Motion(string id, params ConsultationMotionCurve[] curves)
        {
            var motion = ScriptableObject.CreateInstance<ConsultationMotionAsset>();
            motion.motionId = id; motion.clip = new AnimationClip(); motion.duration = 1; motion.curves = curves;
            return motion;
        }
        private static void DisposeMotion(ConsultationMotionAsset motion)
        { Object.DestroyImmediate(motion.clip); Object.DestroyImmediate(motion); }

        [Test]
        public void AWholeRoomMotionSamplesTheVisitorAndPropTogetherAndRestoresOnlyItsOwnChannels()
        {
            var room = new GameObject("ConsultationStage");
            Transform rig = Child(room.transform, "VisitorRig"), prop = Child(room.transform, "Chair");
            Transform head = Child(Child(Child(rig, "Root"), "Hips"), "Head");
            prop.localPosition = new Vector3(3, 2, 1);
            var motion = Motion("gesture", Track("VisitorRig/Root/Hips/Head", ConsultationMotionChannel.EulerX, 0, 40),
                Track("VisitorRig", ConsultationMotionChannel.PositionZ, 0, 2), Track("Chair", ConsultationMotionChannel.PositionX, 3, 5));
            try
            {
                object player = Activator.CreateInstance(FindType("Codetective.Gameplay.ConsultationRoomMotionPlayer"), room.transform);
                Assert.That(Call(player, "TryPlay", motion, null), Is.True);
                Call(player, "Tick", 0.5f);
                Assert.That(rig.localPosition.z, Is.EqualTo(1).Within(0.001f));
                Assert.That(prop.localPosition.x, Is.EqualTo(4).Within(0.001f));
                Assert.That(Quaternion.Angle(head.localRotation, Quaternion.Euler(20, 0, 0)), Is.LessThan(0.01f));
                prop.localPosition = new Vector3(4, 9, 1); // an unrelated gameplay channel
                Call(player, "Tick", 0.5f);
                Assert.That(prop.localPosition.y, Is.EqualTo(9));
                Call(player, "Stop");
                Assert.That(prop.localPosition, Is.EqualTo(new Vector3(3, 9, 1)));
                Assert.That(rig.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(Quaternion.Angle(head.localRotation, Quaternion.identity), Is.LessThan(0.01f));
                Child(room.transform, "Chair"); // ambiguous authoring path
                Assert.That(Call(player, "TryPlay", motion, null), Is.False);
                Assert.That(prop.localPosition, Is.EqualTo(new Vector3(3, 9, 1)));
            }
            finally { DisposeMotion(motion); Object.DestroyImmediate(room); }
        }

        [Test]
        public void RelativeGesturesPreserveTheSeatedPose()
        {
            var room = new GameObject("Room");
            Transform head = Child(room.transform, "Head");
            Quaternion seated = head.localRotation = Quaternion.Euler(-12, 17, 2);
            var motion = Motion("glance", Track("Head", ConsultationMotionChannel.EulerY, 0, 30));
            motion.relativeEuler = true;
            try
            {
                object player = Activator.CreateInstance(FindType("Codetective.Gameplay.ConsultationRoomMotionPlayer"), room.transform);
                Assert.That(Call(player, "TryPlay", motion, null), Is.True);
                Call(player, "Tick", 0.5f);
                Assert.That(Quaternion.Angle(head.localRotation, seated * Quaternion.Euler(0, 15, 0)), Is.LessThan(0.05f));
                Call(player, "Stop");
                Assert.That(Quaternion.Angle(head.localRotation, seated), Is.LessThan(0.05f));
            }
            finally { DisposeMotion(motion); Object.DestroyImmediate(room); }
        }

        [TestCase(ConsultationMotionPlayback.Loop, 0.25f)]
        [TestCase(ConsultationMotionPlayback.HoldLastPose, 1f)]
        [TestCase(ConsultationMotionPlayback.ReturnToIdle, 0f)]
        public void AFinishedMotionLoopsHoldsOrReturnsToTheRecordedPose(ConsultationMotionPlayback playback, float expected)
        {
            var room = new GameObject("Room"); Transform rig = Child(room.transform, "VisitorRig");
            var motion = Motion("pose", Track("VisitorRig", ConsultationMotionChannel.PositionX, 0, 1)); motion.playback = playback;
            try
            {
                object player = Activator.CreateInstance(FindType("Codetective.Gameplay.ConsultationRoomMotionPlayer"), room.transform);
                Assert.That(Call(player, "TryPlay", motion, null), Is.True);
                Call(player, "Tick", 1.25f);
                Assert.That(rig.localPosition.x, Is.EqualTo(expected).Within(0.001f));
                Call(player, "Stop"); Assert.That(rig.localPosition.x, Is.EqualTo(0));
            }
            finally { DisposeMotion(motion); Object.DestroyImmediate(room); }
        }

        [Test]
        public void MovingAPropToThePlayersHandReleasesItsMotionBinding()
        {
            var room = new GameObject("Room"); Transform cup = Child(room.transform, "Cup");
            var hand = new GameObject("Hand");
            var motion = Motion("cup", Track("Cup", ConsultationMotionChannel.PositionX, 0, 1));
            try
            {
                object player = Activator.CreateInstance(FindType("Codetective.Gameplay.ConsultationRoomMotionPlayer"), room.transform);
                Assert.That(Call(player, "TryPlay", motion, null), Is.True);
                cup.SetParent(hand.transform, false); cup.localPosition = new Vector3(5, 4, 3);
                Call(player, "Tick", 0.5f); Call(player, "Stop");
                Assert.That(cup.localPosition, Is.EqualTo(new Vector3(5, 4, 3)));
            }
            finally { DisposeMotion(motion); Object.DestroyImmediate(room); Object.DestroyImmediate(hand); }
        }

        private static SkinnedMeshRenderer Skin(Transform parent, string name, Transform root, Transform bone)
        {
            var skin = Child(parent, name).gameObject.AddComponent<SkinnedMeshRenderer>();
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 },
                bindposes = new[] { bone.worldToLocalMatrix * skin.transform.localToWorldMatrix },
                boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 3).ToArray() };
            mesh.AddBlendShapeFrame("Customization", 100, new Vector3[3], new Vector3[3], new Vector3[3]);
            skin.sharedMesh = mesh; skin.rootBone = root; skin.bones = new[] { bone }; skin.SetBlendShapeWeight(0, 53); return skin;
        }

        [Test]
        public void CompatibleBodyAndModularHairUseTheSameBonesAndKeepCustomization()
        {
            var room = new GameObject("Room"); Transform shared = Child(room.transform, "Root"), sharedHead = Child(Child(shared, "Hips"), "Head");
            var model = new GameObject("Appearance"); Transform modelRoot = Child(model.transform, "Root"), modelHead = Child(Child(modelRoot, "Hips"), "Head");
            Transform hairRoot = Child(Child(modelHead, "Hair"), "Root"), hairHead = Child(Child(hairRoot, "Hips"), "Head");
            SkinnedMeshRenderer body = Skin(model.transform, "Body", modelRoot, modelHead), hair = Skin(modelHead, "HairSkin", hairRoot, hairHead);
            Mesh bodyMesh = body.sharedMesh, hairMesh = hair.sharedMesh;
            try
            {
                MethodInfo bind = FindType("Codetective.Gameplay.ConsultationVisitorRig").GetMethod("TryBind", BindingFlags.Public | BindingFlags.Static);
                object[] arguments = { model, shared, null, null };
                Assert.That(bind.Invoke(null, arguments), Is.True, arguments[3] as string);
                Assert.That(body.bones.Single(), Is.SameAs(sharedHead)); Assert.That(hair.bones.Single(), Is.SameAs(sharedHead));
                Assert.That(body.rootBone, Is.SameAs(shared)); Assert.That(hair.rootBone, Is.SameAs(shared));
                Assert.That(body.sharedMesh, Is.SameAs(bodyMesh)); Assert.That(hair.sharedMesh, Is.SameAs(hairMesh));
                Assert.That(body.GetBlendShapeWeight(0), Is.EqualTo(53)); Assert.That(hair.GetBlendShapeWeight(0), Is.EqualTo(53));
                sharedHead.localRotation = Quaternion.Euler(30, 10, 0);
                Call(arguments[2], "SynchronizeAttachments");
                Assert.That(Quaternion.Angle(modelHead.rotation, sharedHead.rotation), Is.LessThan(0.01f));
            }
            finally { Object.DestroyImmediate(room); Object.DestroyImmediate(model); Object.DestroyImmediate(bodyMesh); Object.DestroyImmediate(hairMesh); }
        }

        [Test]
        public void CampaignVisitorsHaveAnAssignedCharacter()
        {
            var scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            foreach (var visit in scenario.storyVisits.SelectMany(group => group.plan.appointments))
            {
                var profile = scenario.profiles.Character(visit.profileId);
                Assert.That(profile != null && profile.modelPrefab != null, Is.True, visit.id);
            }
        }

        [Test]
        public void WardrobeUsesTheHeadJointAndKeepsTheSourcePrefabUntouched()
        {
            var profiles = AssetDatabase.LoadAssetAtPath<ProfileCatalog>("Assets/1_Core/Presentation/Profiles/MainProfiles.asset");
            Type utility = FindType("Codetective.Gameplay.ProfileModelUtility");
            foreach (var visitor in profiles.characters.Where(p => p != null && p.modelPrefab != null))
            {
                var model = Object.Instantiate(visitor.modelPrefab);
                try
                {
                    utility.GetMethod("Prepare").Invoke(null, new object[] { model });
                    utility.GetMethod("Dress").Invoke(null, new object[] { model, visitor });
                    var skins = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    var head = skins.Single(r => r.name.EndsWith("_head2_lod0"));
                    Assert.That(head.sharedMesh.GetBlendShapeIndex("ClinicSpeak"), Is.GreaterThanOrEqualTo(0), visitor.Id);
                    Assert.That(head.sharedMesh.GetBlendShapeIndex("ClinicBlink"), Is.GreaterThanOrEqualTo(0), visitor.Id);
                    if (visitor.captureMissingPhoto) Assert.That(visitor.photo, Is.Not.Null, visitor.Id);
                    if (visitor.hideHair) Assert.That(skins.Any(r => r.enabled && r.name.StartsWith("npc_haircut_")), Is.False);
                    if (visitor.innerShirt != null)
                        Assert.That(skins.Any(r => r.enabled && r.sharedMaterial == visitor.innerShirt), Is.True, visitor.Id);
                    if (visitor.outerShirt != null)
                        Assert.That(skins.Any(r => r.enabled && r.sharedMaterial == visitor.outerShirt), Is.True, visitor.Id);
                    if (visitor.headAccessory == null) continue;
                    Transform Front(GameObject go) => go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "PivotFront");
                    Assert.That(Front(visitor.modelPrefab), Is.Null);
                    Transform marker = Front(model);
                    Assert.That(marker, Is.Not.Null, visitor.Id);
                    Transform bone = marker.parent.parent;
                    Assert.That(bone.name, Is.EqualTo("Head"));
                    Assert.That(Vector3.Distance(bone.InverseTransformPoint(marker.position), .1f * Vector3.forward), Is.LessThan(.001f));
                }
                finally { Object.DestroyImmediate(model); }
            }
        }

        [Test]
        public void VisitorsKeepTheirOwnSeatedPoseAtRestAndReleaseEverySharedJoint()
        {
            var profiles = AssetDatabase.LoadAssetAtPath<ProfileCatalog>("Assets/1_Core/Presentation/Profiles/MainProfiles.asset");
            var actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/npc_casual_set_00/Prefabs/npc_csl_00_character_02m_01.prefab"));
            var authored = Motion("reach", Track("VisitorRig/Root/Hips/Spine/LeftArm", ConsultationMotionChannel.EulerX, 0, 15));
            try
            {
                Transform root = actor.transform.Find("Root"), hips = root.Find("Hips"), spine = hips.Find("Spine");
                var original = root.GetComponentsInChildren<Transform>().ToDictionary(t => t, t => (t.localPosition, t.localRotation));
                Quaternion? previous = null;
                foreach (string id in new[] { "regularVisitor", "client", "waitingGuest", "regularVisitor" })
                {
                    var profile = profiles.Character(id);
                    object presence = Activator.CreateInstance(FindType("Codetective.Gameplay.VisitorPresence"),
                        root.gameObject, actor, id, profile.gestureTempo, profile.manner, false);
                    for (int sample = 0; sample < 2; sample++)
                    {
                        Call(presence, "Sample", .55f, true, null, 0f, false, false, null);
                        Assert.That(hips.localPosition, Is.EqualTo(original[hips].localPosition));
                        Assert.That(Quaternion.Angle(spine.localRotation, original[spine].localRotation), Is.GreaterThan(5f), id);
                        if (sample == 0 && previous.HasValue)
                            Assert.That(Quaternion.Angle(spine.localRotation, previous.Value), Is.GreaterThan(5f), id);
                        previous = spine.localRotation;
                        Call(presence, "Restore");
                        foreach (var pair in original)
                        {
                            Assert.That(pair.Key.localPosition, Is.EqualTo(pair.Value.localPosition), pair.Key.name);
                            Assert.That(Quaternion.Angle(pair.Key.localRotation, pair.Value.localRotation), Is.LessThan(.1f), pair.Key.name);
                        }
                    }
                    Call(presence, "Sample", .55f, true, null, 0f, false, false, authored);
                    Assert.That(Quaternion.Angle(spine.localRotation, original[spine].localRotation), Is.LessThan(.1f));
                    Call(presence, "Restore");
                }
            }
            finally { DisposeMotion(authored); Object.DestroyImmediate(actor); }
        }

        [Test]
        public void SentencePacingRespectsTheCharacterAndFreezesDuringASip()
        {
            var profiles = AssetDatabase.LoadAssetAtPath<ProfileCatalog>("Assets/1_Core/Presentation/Profiles/MainProfiles.asset");
            foreach (string id in new[] { "client", "waitingGuest" })
            {
                object voice = Activator.CreateInstance(FindType("Codetective.Gameplay.VisitorSpeech"));
                var type = voice.GetType();
                type.GetProperty("SentencePause").SetValue(voice, profiles.Character(id).manner.sentencePause);
                int Index() => (int)type.GetProperty("PhraseIndex").GetValue(voice);
                Call(voice, "Begin", new ConsultationLine { sentence = "네. 잠시만요." });
                Call(voice, "Tick", .45f, 0f);
                int phrase = Index();
                Assert.That(phrase, Is.EqualTo(id == "client" ? 1 : 0));
                Call(voice, "Tick", 1f, 1f);
                Assert.That(Index(), Is.EqualTo(phrase));
                Assert.That((float)type.GetProperty("Delivery").GetValue(voice), Is.Zero);
                Call(voice, "Tick", .4f, 0f);
                Assert.That(Index(), Is.EqualTo(1));
                Call(voice, "Tick", 4f, 0f);
                Assert.That((float)type.GetProperty("Delivery").GetValue(voice), Is.Zero);
            }
        }

        [Test]
        public void SeatedGesturesKeepTheWristAndElbowWithinReachThroughoutTheStroke()
        {
            const string path = "Assets/1_Core/Scenes/MainScene/MainScene.unity";
            var room = SceneManager.GetSceneByPath(path);
            bool opened = !room.isLoaded;
            if (opened) room = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            GameObject sampleRig = null;
            var book = new GameObject("Book");
            var lunch = new GameObject("Box");
            try
            {
                var rig = room.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(t => t.name == "VisitorRig");
                // Never pose the scene instance, including when the room was already open.
                sampleRig = Object.Instantiate(rig.Find("Root").gameObject);
                var bones = sampleRig.GetComponentsInChildren<Transform>(true);
                var rest = bones.Select(bone => bone.localRotation).ToArray();
                Transform Bone(string name) => Array.Find(bones, t => t.name == name);
                var profiles = AssetDatabase.LoadAssetAtPath<ProfileCatalog>("Assets/1_Core/Presentation/Profiles/MainProfiles.asset");
                var giftType = FindType("Codetective.Gameplay.VisitorGift");
                var loader = FindType("Codetective.Gameplay.ClinicPropModels").GetMethod("TryAttach");
                Assert.That(loader.Invoke(null, new object[] { book.transform, "Notebook" }), Is.True);
                Assert.That(loader.Invoke(null, new object[] { lunch.transform, "LunchBox" }), Is.True);
                var postureType = FindType("Codetective.Gameplay.VisitorPosture");
                var actingType = FindType("Codetective.Gameplay.VisitorActing");
                var speechType = FindType("Codetective.Gameplay.VisitorSpeech");
                var left = Bone("LeftHand");
                var right = Bone("RightHand");
                var hips = Bone("Hips");

                void CheckSupport(Transform wrist, string side, VisitorHandRest support, string sample)
                {
                    Vector3 anchor = hips.position + hips.rotation * support.armrest;
                    if (support.armrest.sqrMagnitude == 0)
                    {
                        Assert.That(support.alongThigh, Is.InRange(.35f, .85f), sample);
                        Assert.That(support.height, Is.InRange(.08f, .2f), sample);
                        var lap = Vector3.Lerp(Bone(side + "UpLeg").position, Bone(side + "Leg").position,
                            support.alongThigh);
                        anchor = lap + hips.up * support.height;
                    }
                    // Allow a small lateral offset so fingers can follow the outside of the thigh.
                    Vector3 gap = wrist.position - anchor;
                    Assert.That(gap.magnitude, Is.LessThan(.025f), sample);
                    Assert.That(Mathf.Abs(Vector3.Dot(gap, hips.up)), Is.LessThan(.003f), sample);
                    Vector3 palm = wrist == left ? -wrist.up : wrist.up;
                    Assert.That(Vector3.Dot(palm, hips.up), Is.LessThan(-.75f), sample);
                }

                void CheckArm(Transform wrist, string sample)
                {
                    Transform elbow = wrist.parent, shoulder = elbow.parent;
                    float flexion = Vector3.Angle(elbow.position - shoulder.position, wrist.position - elbow.position);
                    Assert.That(flexion, Is.InRange(35f, 139f), sample);
                    // Include palm roll. The knuckles can still point in the right
                    // direction even when the sleeve has twisted through 180 degrees.
                    Assert.That(Quaternion.Angle(Quaternion.identity, wrist.localRotation), Is.LessThan(36f), sample);
                }

                int checkedVisitors = 0;
                foreach (var profile in profiles.characters)
                {
                    if (profile == null || profile.manner.routine?.library == null) continue;
                    var routine = profile.manner.routine;
                    var posture = Activator.CreateInstance(postureType, profile.manner, (Func<string, Transform>)Bone);
                    for (int visit = 0; visit < 2; visit++)
                    {
                        var still = new ConsultationLine { gestureId = "still", sentence = "잠시만요." };
                        var acting = Activator.CreateInstance(actingType, routine);
                        var voice = Activator.CreateInstance(speechType);
                        Call(acting, "StartVisit", visit, 0);
                        Call(acting, "Begin", still);
                        Call(voice, "Begin", still);
                        Call(posture, "Apply", voice, 1f, 1f, 0f, null, 0f, acting, false);
                        CheckSupport(left, "Left", profile.manner.leftRest, profile.Id);
                        CheckSupport(right, "Right", profile.manner.rightRest, profile.Id);
                        Vector3 freeHand = right.position;
                        for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rest[i];

                        var small = Activator.CreateInstance(giftType, book.transform, Vector3.zero, profile.manner.palmDepth);
                        Call(small, "Advance", 1f, 0f);
                        Call(posture, "Apply", voice, 1f, 1f, 0f, small, 0f, acting, false);
                        Assert.That(Vector3.Dot(-left.up, hips.up), Is.GreaterThan(.9f), profile.Id);
                        Assert.That(Vector3.Distance(right.position, freeHand), Is.LessThan(.003f), profile.Id);
                        CheckArm(left, profile.Id);
                        for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rest[i];
                        var box = Activator.CreateInstance(giftType, lunch.transform, Vector3.zero, profile.manner.palmDepth);
                        for (int frame = 0; frame < 36; frame++)
                        {
                            Call(box, "Advance", 1f / 12, 0f);
                            Call(posture, "Apply", voice, 1f, 1f, 0f, box, 0f, acting, false);
                            Call(box, "Place", left, right);
                            CheckArm(left, profile.Id);
                            CheckArm(right, profile.Id);
                            if (frame >= 11)
                            {
                                Vector3 center = lunch.transform.position;
                                Assert.That(Vector3.Dot(left.position - center, hips.right), Is.LessThan(-.05f), profile.Id);
                                Assert.That(Vector3.Dot(right.position - center, hips.right), Is.GreaterThan(.05f), profile.Id);
                                Assert.That(Vector3.Dot(lunch.transform.up, hips.up), Is.GreaterThan(.96f), profile.Id);
                                Assert.That(lunch.transform.localScale, Is.EqualTo(Vector3.one));
                            }
                            for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rest[i];
                        }
                    }
                    foreach (string cue in routine.personal.Concat(routine.library.speaking).Select(g => g.id).Append("habit"))
                    for (int visit = 0; visit < 2; visit++)
                    {
                        var line = new ConsultationLine
                        {
                            sentence = "지금 이 이야기를 조금 더 해도 괜찮을까요?", gestureId = cue,
                            responses = visit == 0 ? Array.Empty<string>() : new[] { "네" }
                        };
                        var acting = Activator.CreateInstance(actingType, routine);
                        var voice = Activator.CreateInstance(speechType);
                        Call(acting, "StartVisit", visit, 0);
                        Call(acting, "Begin", line);
                        Call(voice, "Begin", line);
                        for (int frame = 0; frame < 24; frame++)
                        {
                            Call(voice, "Tick", .125f, 0f);
                            Call(acting, "Tick", voice, .125f, false);
                            Call(posture, "Apply", voice, 1f, 1f, 0f, null, 0f, acting, false);
                            string sample = profile.Id + " / " + cue + " / " + frame;
                            CheckArm(left, sample);
                            CheckArm(right, sample);
                            Assert.That(Vector3.Distance(left.position, right.position), Is.GreaterThan(.15f), sample);
                            for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rest[i];
                        }
                    }
                    checkedVisitors++;
                }
                Assert.That(checkedVisitors, Is.GreaterThanOrEqualTo(10));
            }
            finally
            {
                Object.DestroyImmediate(book);
                Object.DestroyImmediate(lunch);
                if (sampleRig != null) Object.DestroyImmediate(sampleRig);
                if (opened && room.IsValid()) EditorSceneManager.CloseScene(room, true);
            }
        }

        [Test]
        public void OpeningCuesPauseForHandoffsThenGiveWayToListeningAndRest()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ProfileCatalog>("Assets/1_Core/Presentation/Profiles/MainProfiles.asset");
            var routine = catalog.Character("June").manner.routine;
            var actingType = FindType("Codetective.Gameplay.VisitorActing");
            var acting = Activator.CreateInstance(actingType, routine);
            var other = Activator.CreateInstance(actingType, routine);
            var voice = Activator.CreateInstance(FindType("Codetective.Gameplay.VisitorSpeech"));
            var line = new ConsultationLine { sentence = "이거요.", gestureId = "passCorner", responses = new[] { "네", "아니요" } };
            string Current(bool offer = false) => (string)Call(acting, "CurrentId", offer);
            Call(acting, "StartVisit", 0, 0);
            Call(acting, "Begin", line);
            Call(voice, "Begin", line);
            Call(other, "StartVisit", 1, 0);
            Call(other, "Begin", new ConsultationLine { sentence = "다시 왔어요." });
            string previous = (string)Call(other, "CurrentId", false);
            Assert.That(Current(), Is.EqualTo("passCorner"));
            Assert.That(previous, Is.Not.EqualTo("passCorner"));
            Call(acting, "Respond", true, true);
            Assert.That(Current(true), Is.EqualTo(routine.library.takeCoffee.id));
            Call(acting, "Tick", voice, 3.5f, true);
            Assert.That(Current(), Is.EqualTo("passCorner"));
            var seen = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 550; i++)
            {
                Call(voice, "Tick", .1f, 0f);
                Call(acting, "Tick", voice, .1f, false);
                string id = Current();
                if (!string.IsNullOrEmpty(id) && seen.LastOrDefault() != id) seen.Add(id);
            }
            Assert.That(seen.Take(3), Is.EqualTo(new[] { "passCorner", routine.listening[0].id, routine.idle[0].id }));
            Assert.That(seen, Is.SupersetOf(routine.idle.Concat(routine.listening).Select(action => action.id)));
            Assert.That((string)Call(other, "CurrentId", false), Is.EqualTo(previous));
        }

        [Test]
        public void InterruptedWalkAndDepartureRestoreTheSharedSkeletonExactly()
        {
            var actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/npc_casual_set_00/Prefabs/npc_csl_00_character_02m_01.prefab"));
            try
            {
                Transform root = actor.transform.Find("Root"), hips = root.Find("Hips");
                var initial = root.GetComponentsInChildren<Transform>().ToDictionary(t => t, t => (t.localPosition, t.localRotation));
                object walk = Activator.CreateInstance(FindType("Codetective.Gameplay.VisitorEntrance"), root);
                foreach (bool entering in new[] { true, false })
                {
                    Call(walk, "Sample", .28f, entering);
                    Assert.That(Vector3.Distance(hips.localPosition, initial[hips].localPosition), Is.GreaterThan(.2f));
                    Call(walk, "Sample", .83f, entering);
                    Call(walk, "Restore");
                    foreach (var pair in initial)
                    {
                        Assert.That(Vector3.Distance(pair.Key.localPosition, pair.Value.localPosition), Is.LessThan(.0001f));
                        Assert.That(Quaternion.Angle(pair.Key.localRotation, pair.Value.localRotation), Is.LessThan(.1f));
                    }
                }
            }
            finally { Object.DestroyImmediate(actor); }
        }

        [Test]
        public void SilentSpeechPausesForTheCupAndRestsWhileWaitingForAnAnswer()
        {
            object voice = Activator.CreateInstance(FindType("Codetective.Gameplay.VisitorSpeech"));
            float Read(string key) => (float)voice.GetType().GetProperty(key).GetValue(voice);
            Call(voice, "Begin", new ConsultationLine { sentence = "아, 그럴까요?", emotion = ConsultationEmotion.Curious });
            Call(voice, "Tick", .069f, 0f);
            Assert.That(Read("Mouth"), Is.GreaterThan(.3f));
            Call(voice, "Tick", 2f, 1f);
            Assert.That(Read("Mouth"), Is.Zero);
            Call(voice, "Tick", .01f, 0f);
            Assert.That(Read("Mouth"), Is.GreaterThan(.3f));
            Call(voice, "Tick", 12f, 0f);
            Assert.That(Read("Mouth"), Is.Zero);
            Assert.That(Read("Expression"), Is.Zero);
        }

        [Test]
        public void TheExistingPatientPrefabsAllBindToTheReferenceCharacterSkeleton()
        {
            GameObject reference = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/npc_casual_set_00/Prefabs/npc_csl_00_character_02m_01.prefab"));
            ProfileCatalog profiles = AssetDatabase.LoadAssetAtPath<ProfileCatalog>("Assets/1_Core/Presentation/Profiles/MainProfiles.asset");
            try
            {
                Transform shared = reference.transform.Find("Root"); Assert.That(shared, Is.Not.Null);
                MethodInfo bind = FindType("Codetective.Gameplay.ConsultationVisitorRig").GetMethod("TryBind", BindingFlags.Public | BindingFlags.Static);
                foreach (CharacterProfileAsset profile in profiles.characters.Where(profile => profile != null && profile.modelPrefab != null))
                {
                    GameObject model = Object.Instantiate(profile.modelPrefab);
                    try
                    {
                        object[] arguments = { model, shared, null, null };
                        Assert.That(bind.Invoke(null, arguments), Is.True, profile.Id + ": " + arguments[3]);
                        foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(skin => skin.sharedMesh != null && skin.bones.Length > 0))
                            Assert.That(skin.bones.All(bone => bone == shared || bone.IsChildOf(shared)), Is.True, profile.Id + " / " + skin.name);
                    }
                    finally { Object.DestroyImmediate(model); }
                }
            }
            finally { Object.DestroyImmediate(reference); }
        }

        [Test]
        public void AGuestCupFollowsTheCommonRightHandAndLeavingRestoresTheAuthoredPose()
        {
            var character = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/npc_casual_set_00/Prefabs/npc_csl_00_character_02m_01.prefab"));
            var cup = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/1930s Office Pack/Prefabs/Saucer_Mug.prefab"));
            var root = character.transform.Find("Root");
            Transform Bone(string id) => root.GetComponentsInChildren<Transform>().Single(t => t.name == id);
            Transform wrist = Bone("RightHand"), arm = Bone("RightArm"), head = Bone("Head");
            var original = arm.localRotation;
            Transform thumb = Bone("RightHandThumb1");
            var thumbStart = thumb.localRotation;
            object interaction = null;
            try
            {
                var game = ClinicScenario.Create();
                game.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { new PatientAppointment
                {
                    id = "cup", dialogue = new[] { new ConsultationLine { sentence = "안녕하세요." } }
                } } });
                game.Tick(1);
                game.AdvanceVisitPresentation(game.CurrentAppointment.id, VisitPhase.Arriving);
                interaction = Activator.CreateInstance(FindType("Codetective.Gameplay.VisitorHandoff"), root.gameObject,
                    cup.transform, new Action<HoldableItem>(_ => { }), "손님");
                Call(interaction, "AfterMotion", game, 0f);
                Assert.That(root.GetComponentsInChildren<ItemDropTarget>().All(t => t.CanReceive), Is.True);
                Assert.That(head.GetComponentInChildren<ItemDropTarget>(), Is.Not.Null);
                Assert.That(game.OfferToGuest(KernelRuntime.GuestCoffeeId).Accepted, Is.True);
                Call(interaction, "AfterMotion", game, 0f);
                Assert.That(cup.activeSelf, Is.False);
                var mug = root.Find("VisitorMug");
                Assert.That(mug, Is.Not.Null);
                Assert.That(mug.Find("Mug_2"), Is.Not.Null);
                Assert.That(mug.Find("Tea_2"), Is.Not.Null);
                Assert.That(mug.GetComponentsInChildren<Collider>(), Is.Empty);
                Assert.That(Vector3.Distance(mug.position, wrist.position), Is.LessThan(0.18f));
                Vector3 grip = wrist.InverseTransformPoint(mug.position);
                Quaternion gripRotation = Quaternion.Inverse(wrist.rotation) * mug.rotation;
                float rest = Vector3.Distance(mug.position, head.position);
                Call(interaction, "BeforeMotion");
                Assert.That(Quaternion.Angle(original, arm.localRotation), Is.LessThan(0.1f));
                Assert.That(Quaternion.Angle(thumb.localRotation, thumbStart), Is.LessThan(.1f));
                Call(interaction, "AfterMotion", game, 2f);
                Assert.That(Vector3.Distance(mug.position, head.position), Is.LessThan(rest));
                Assert.That(Vector3.Distance(wrist.InverseTransformPoint(mug.position), grip), Is.LessThan(.001f));
                Assert.That(Quaternion.Angle(Quaternion.Inverse(wrist.rotation) * mug.rotation, gripRotation),
                    Is.LessThan(.1f));
                Assert.That(Quaternion.Angle(Quaternion.identity, wrist.localRotation), Is.LessThan(36f));
                Assert.That(Quaternion.Angle(thumb.localRotation, thumbStart), Is.GreaterThan(1));
                game.Reply();
                Call(interaction, "BeforeMotion");
                Call(interaction, "AfterMotion", game, 0f);
                Assert.That(root.GetComponentsInChildren<ItemDropTarget>(), Is.Empty);
                Call(interaction, "Clear", true);
                interaction = null;
                Assert.That(Quaternion.Angle(original, arm.localRotation), Is.LessThan(0.1f));
                Assert.That(Quaternion.Angle(thumb.localRotation, thumbStart), Is.LessThan(.1f));
                Assert.That(cup.activeSelf, Is.True);
                Assert.That(mug == null, Is.True);
                Assert.That(root.GetComponentsInChildren<ItemDropTarget>(true), Is.Empty);
            }
            finally
            {
                if (interaction != null) Call(interaction, "Clear", true);
                Object.DestroyImmediate(character);
                Object.DestroyImmediate(cup);
            }
        }

        [Test]
        public void DialogueLineChangesRestartTheMotionWithoutAccumulatingProfileOffsets()
        {
            var room = new GameObject("Room"); room.SetActive(false);
            Transform rig = Child(room.transform, "VisitorRig"), sharedRoot = Child(rig, "Root"), hips = Child(sharedRoot, "Hips"); hips.localPosition = Vector3.up;
            Transform arm = Child(hips, "Arm"); arm.localPosition = Vector3.right * 0.5f;
            var basis = new GameObject("RigBasis"); Transform basisHip = Child(Child(basis.transform, "Root"), "Hips"); basisHip.localPosition = Vector3.up;
            Child(basisHip, "Arm").localPosition = Vector3.right * 0.5f;
            Transform prop = Child(room.transform, "Chair");
            var source = new GameObject("Appearance"); Transform sourceRoot = Child(source.transform, "Root"), sourceHip = Child(sourceRoot, "Hips");
            sourceHip.localPosition = Vector3.up; Child(sourceHip, "Arm").localPosition = Vector3.right * 0.4f;
            Mesh mesh = Skin(source.transform, "Body", sourceRoot, sourceHip).sharedMesh;
            var profile = ScriptableObject.CreateInstance<CharacterProfileAsset>(); profile.worldId = "client"; profile.modelPrefab = source;
            profile.seatOffset = new Vector3(0.2f, 0, 0); profile.modelScale = Vector3.one * 1.2f;
            var profiles = ScriptableObject.CreateInstance<ProfileCatalog>(); profiles.characters = new[] { profile };
            var presentation = ScriptableObject.CreateInstance<DialoguePresentationDefinition>();
            var motion = Motion("move", Track("VisitorRig", ConsultationMotionChannel.PositionX, 0, 1), Track("Chair", ConsultationMotionChannel.PositionZ, 0, 1),
                Track("VisitorRig/Root/Hips/Arm", ConsultationMotionChannel.PositionX, 0.5f, 0.7f));
            presentation.motions = new[] { motion };
            var system = new GameObject("Visit"); system.SetActive(false);
            try
            {
                var stage = room.AddComponent(FindType("Codetective.Gameplay.ConsultationMotionStage")); Set(stage, "visitorRig", rig); Set(stage, "skeletonRoot", sharedRoot);
                Set(stage, "rigBasisPrefab", basis);
                var visits = system.AddComponent(FindType("Codetective.Gameplay.ClinicVisitPresentation")); Set(visits, "motionStage", stage); Set(visits, "seatPoseReference", rig);
                Call(visits, "Configure", profiles, null, presentation);
                KernelRuntime runtime = ClinicScenario.Create(); runtime.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { new PatientAppointment
                { id = "visit", dialogue = new[] { new ConsultationLine { sentence = "첫 대사", motionId = "move" },
                    new ConsultationLine { sentence = "둘째 대사", motionId = "move" }, new ConsultationLine { sentence = "기본 자세" } } } } });
                runtime.Tick(1); runtime.AdvanceVisitPresentation(runtime.CurrentAppointment.id, VisitPhase.Arriving);
                Call(visits, "Initialize", runtime);
                Call(visits, "SyncMotion", runtime, 0.5f);
                Assert.That(hips.position.x, Is.EqualTo(0.7f).Within(0.001f));
                Assert.That(hips.position.y, Is.EqualTo(1f).Within(0.001f));
                Assert.That(prop.localPosition.z, Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(arm.localPosition.x, Is.EqualTo(0.5f).Within(0.001f)); // authored 0.6, narrower profile -0.1
                runtime.Reply(); Call(visits, "SyncMotion", runtime, 0f);
                Assert.That(hips.position.x, Is.EqualTo(0.2f).Within(0.001f)); Assert.That(prop.localPosition.z, Is.EqualTo(0));
                Assert.That(arm.localPosition.x, Is.EqualTo(0.4f).Within(0.001f));
                Call(visits, "SyncMotion", runtime, 0.75f);
                Assert.That(hips.position.x, Is.EqualTo(0.95f).Within(0.001f));
                runtime.Reply(); Call(visits, "SyncMotion", runtime, 0f);
                Assert.That(hips.position.x, Is.EqualTo(0.2f).Within(0.001f)); Assert.That(rig.localScale.x, Is.EqualTo(1.2f).Within(0.001f));
                Assert.That(prop.localPosition.z, Is.EqualTo(0));
                Assert.That(arm.localPosition.x, Is.EqualTo(0.4f).Within(0.001f));
                Call(visits, "Hide"); Assert.That(rig.localPosition, Is.EqualTo(Vector3.zero)); Assert.That(rig.localScale, Is.EqualTo(Vector3.one));
                Assert.That(arm.localPosition.x, Is.EqualTo(0.5f).Within(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(system); Object.DestroyImmediate(room); Object.DestroyImmediate(basis); Object.DestroyImmediate(source); Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(profile); Object.DestroyImmediate(profiles); Object.DestroyImmediate(presentation); DisposeMotion(motion);
            }
        }

        [Test]
        public void TheNativeClipExportsItsTransformKeysAndRejectsNonTransformBindings()
        {
            var motion = Motion("authoring");
            try
            {
                MethodInfo refresh = FindType("Codetective.CaseEditor.ConsultationMotionAuthoring").GetMethod("Refresh", BindingFlags.Static | BindingFlags.NonPublic);
                EditorCurveBinding binding = EditorCurveBinding.FloatCurve("VisitorRig", typeof(Transform), "m_LocalPosition.x");
                AnimationUtility.SetEditorCurve(motion.clip, binding, AnimationCurve.Linear(0, 0, 1, 2));
                refresh.Invoke(null, new object[] { motion, false });
                Assert.That(motion.IsReady, Is.True, motion.bindingError);
                Assert.That(motion.curves.Single(curve => curve.channel == ConsultationMotionChannel.PositionX).curve.Evaluate(1), Is.EqualTo(2));
                AnimationUtility.SetEditorCurve(motion.clip, binding, AnimationCurve.Linear(0, 0, 1, 3));
                refresh.Invoke(null, new object[] { motion, false });
                Assert.That(motion.curves.Single(curve => curve.channel == ConsultationMotionChannel.PositionX).curve.Evaluate(1), Is.EqualTo(3));
                AnimationUtility.SetEditorCurve(motion.clip, EditorCurveBinding.FloatCurve("Lamp", typeof(Light), "m_Intensity"), AnimationCurve.Linear(0, 1, 1, 0));
                refresh.Invoke(null, new object[] { motion, false }); Assert.That(motion.IsReady, Is.False); Assert.That(motion.curves, Is.Empty);
            }
            finally { DisposeMotion(motion); }
        }

        [Test]
        public void TheShippedMotionIsRegisteredAndCanBeRebuiltFromTheNativeRoomClip()
        {
            DialoguePresentationDefinition library = AssetDatabase.LoadAssetAtPath<DialoguePresentationDefinition>("Assets/1_Core/Story/DialoguePresentation.asset");
            ConsultationMotionAsset registered = library.Motion("adjust_seat"); Assert.That(registered, Is.Not.Null);
            ConsultationMotionAsset copy = Object.Instantiate(registered);
            try
            {
                MethodInfo refresh = FindType("Codetective.CaseEditor.ConsultationMotionAuthoring").GetMethod("Refresh", BindingFlags.Static | BindingFlags.NonPublic);
                refresh.Invoke(null, new object[] { copy, false });
                Assert.That(copy.IsReady, Is.True, copy.bindingError);
                Assert.That(copy.curves.Select(curve => curve.path).Distinct().OrderBy(path => path).ToArray(),
                    Is.EqualTo(new[] { "Counsel_Sofa", "VisitorRig" }));
            }
            finally { Object.DestroyImmediate(copy); }
        }
    }
}
#endif
