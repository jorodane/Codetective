using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Codetective.Gameplay
{
    /// <summary>Use the actual shared scene skeleton for all compatible skin
    /// meshes, including clothing and hair rigs in the modular NPC pack.</summary>
    public sealed class ConsultationVisitorRig
    {
        private sealed class SkinBinding
        {
            public SkinnedMeshRenderer renderer;
            public Transform root;
            public Transform[] bones;
        }

        private sealed class BoneShape
        {
            public Transform bone;
            public Vector3 positionDelta, scaleRatio;
            public Vector3 authoredPosition, authoredScale;
        }

        private readonly KeyValuePair<Transform, Transform>[] attachmentBones;
        private readonly BoneShape[] shape;
        private bool shapeApplied;
        private ConsultationVisitorRig(Dictionary<Transform, Transform> bones, Transform primary, Transform basis)
        {
            // Keep the source hierarchy available for non-skinned accessories
            // and blendshape renderers. It is never an independent Animator.
            attachmentBones = bones.OrderBy(pair => Depth(pair.Key)).ToArray();
            var adjustments = new List<BoneShape>();
            var shaped = new HashSet<Transform>();
            if (primary != null && basis != null)
                foreach (var pair in attachmentBones)
                {
                    if (NearestRoot(pair.Key, primary.name) != primary || !shaped.Add(pair.Value)) continue;
                    var parts = new Stack<string>();
                    for (Transform at = pair.Key; at != primary; at = at.parent) parts.Push(at.name);
                    Transform rest = parts.Count == 0 ? basis : ConsultationRoomMotionPlayer.Resolve(basis, string.Join("/", parts));
                    if (rest == null) continue;
                    Vector3 delta = pair.Key.localPosition - rest.localPosition;
                    Vector3 originalScale = rest.localScale, sourceScale = pair.Key.localScale;
                    var ratio = new Vector3(Ratio(sourceScale.x, originalScale.x), Ratio(sourceScale.y, originalScale.y), Ratio(sourceScale.z, originalScale.z));
                    if (delta.sqrMagnitude < 0.00000001f && (ratio - Vector3.one).sqrMagnitude < 0.00000001f) continue;
                    // Male/female NPCs have the same axes and hierarchy but
                    // different shoulder bind positions. Preserve those shape
                    // differences on the common skeleton, not in the motion.
                    adjustments.Add(new BoneShape { bone = pair.Value, positionDelta = delta, scaleRatio = ratio });
                }
            shape = adjustments.ToArray();
        }

        public static bool TryBind(GameObject appearance, Transform sharedRoot, out ConsultationVisitorRig binding, out string error)
            => TryBindWithBasis(appearance, sharedRoot, null, out binding, out error);

        public static bool TryBindWithBasis(GameObject appearance, Transform sharedRoot, Transform basisRoot,
            out ConsultationVisitorRig binding, out string error)
        {
            binding = null; error = "";
            if (appearance == null || sharedRoot == null)
            { error = "상담용 공용 뼈대 또는 인물 모델이 없습니다."; return false; }

            var mapping = new Dictionary<Transform, Transform>();
            var skins = new List<SkinBinding>();
            Transform ResolveBone(Transform bone)
            {
                if (bone == null) return null;
                if (mapping.TryGetValue(bone, out Transform target)) return target;
                var path = new Stack<string>();
                for (Transform at = bone; at != null && at != appearance.transform; at = at.parent)
                {
                    // Hair/beard prefabs can own another Root/Hips hierarchy.
                    // Resolve relative to that rig's root, not by a global name
                    // search that could accidentally select the hair's bones.
                    if (at.name == sharedRoot.name)
                    {
                        if (!at.IsChildOf(appearance.transform)) return null;
                        target = path.Count == 0 ? sharedRoot : ConsultationRoomMotionPlayer.Resolve(sharedRoot, string.Join("/", path));
                        if (target != null) mapping[bone] = target;
                        return target;
                    }
                    path.Push(at.name);
                }
                return null;
            }

            foreach (SkinnedMeshRenderer renderer in appearance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Transform[] original = renderer.bones;
                if (renderer.sharedMesh == null || original == null || original.Length == 0) continue;
                Transform[] mapped = original.Select(ResolveBone).ToArray();
                Transform root = renderer.rootBone != null ? ResolveBone(renderer.rootBone) : sharedRoot;
                if (root == null || mapped.Any(bone => bone == null))
                {
                    error = "공용 뼈대와 호환되지 않는 스킨: " + renderer.name;
                    return false;
                }
                skins.Add(new SkinBinding { renderer = renderer, root = root, bones = mapped });
            }
            if (skins.Count == 0) { error = "공용 뼈대에 연결할 스킨 메시가 없습니다."; return false; }

            // Check the complete appearance before altering any renderer. This
            // preserves a usable original model on incompatibility.
            foreach (SkinBinding skin in skins)
            {
                skin.renderer.bones = skin.bones;
                skin.renderer.rootBone = skin.root;
                skin.renderer.updateWhenOffscreen = true;
            }
            // Include the model's own named bones even if no skin weights use
            // them (e.g. a prop attachment on the hand).
            foreach (Transform bone in appearance.GetComponentsInChildren<Transform>(true)) ResolveBone(bone);
            binding = new ConsultationVisitorRig(mapping, appearance.transform.Find(sharedRoot.name), basisRoot);
            return true;
        }

        public void ApplyShape()
        {
            if (shapeApplied) return;
            foreach (BoneShape part in shape)
            {
                if (part.bone == null) continue;
                part.authoredPosition = part.bone.localPosition; part.authoredScale = part.bone.localScale;
                part.bone.localPosition += part.positionDelta;
                part.bone.localScale = Vector3.Scale(part.authoredScale, part.scaleRatio);
            }
            shapeApplied = true;
        }

        public void RemoveShape()
        {
            if (!shapeApplied) return;
            foreach (BoneShape part in shape)
            {
                if (part.bone == null) continue;
                part.bone.localPosition = part.authoredPosition; part.bone.localScale = part.authoredScale;
            }
            shapeApplied = false;
        }

        public void SynchronizeAttachments()
        {
            foreach (var pair in attachmentBones)
            {
                if (pair.Key == null || pair.Value == null) continue;
                pair.Key.SetPositionAndRotation(pair.Value.position, pair.Value.rotation);
                pair.Key.localScale = pair.Value.localScale;
            }
        }

        private static int Depth(Transform bone)
        { int depth = 0; for (; bone != null; bone = bone.parent) depth++; return depth; }
        private static Transform NearestRoot(Transform bone, string name)
        { for (; bone != null; bone = bone.parent) if (bone.name == name) return bone; return null; }
        private static float Ratio(float value, float basis) => Mathf.Abs(basis) > 0.00001f ? value / basis : 1f;
    }
}
