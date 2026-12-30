using UnityEngine;

namespace Codetective.Gameplay
{
    /// <summary>The room's Animation authoring root. Its posed visitor is a
    /// visible reference in edit mode, and a hidden common skeleton in play.</summary>
    public sealed class ConsultationMotionStage : MonoBehaviour
    {
        [SerializeField] private Transform visitorRig;
        [Tooltip("Use the model's Root child when no explicit skeleton is assigned.")]
        [SerializeField] private Transform skeletonRoot;
        [Tooltip("Unposed source prefab of the shared rig. Used to preserve a visitor's differing body proportions.")]
        [SerializeField] private GameObject rigBasisPrefab;
        [Tooltip("Used by Unity's Animation window, not by the in-game dialogue player.")]
        [SerializeField] private Animator authoringAnimator;
        private ConsultationRoomMotionPlayer player;
        private ConsultationVisitorRig appearance;
        private Vector3 offset, scale = Vector3.one;
        private Vector3 authoredPosition, authoredScale;
        private Transform hips;
        private bool profileApplied;

        public Transform VisitorRig => visitorRig;
        public Transform SkeletonRoot => skeletonRoot;
        public ConsultationMotionAsset ActiveMotion => player?.Active;

        private void Awake() => Initialize();

        public void Initialize()
        {
            if (player != null) return;
            player = new ConsultationRoomMotionPlayer(transform);
            if (authoringAnimator == null) authoringAnimator = GetComponent<Animator>();
            if (authoringAnimator != null) authoringAnimator.enabled = false;
            if (visitorRig == null) return;
            if (skeletonRoot == null) skeletonRoot = visitorRig.Find("Root");
            hips = skeletonRoot != null ? skeletonRoot.Find("Hips") : null;
            ProfileModelUtility.Prepare(visitorRig.gameObject);
            foreach (Renderer renderer in visitorRig.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            visitorRig.gameObject.SetActive(true);
        }

        public bool TryAttach(GameObject model, CharacterProfileAsset profile, out string error)
        {
            Initialize(); ClearAppearance();
            if (visitorRig == null) { error = "상담용 공용 캐릭터가 없습니다."; return false; }
            Transform basis = rigBasisPrefab != null && skeletonRoot != null ? rigBasisPrefab.transform.Find(skeletonRoot.name) : null;
            if (!ConsultationVisitorRig.TryBindWithBasis(model, skeletonRoot, basis, out ConsultationVisitorRig bound, out error)) return false;
            appearance = bound;
            // The model is an appearance container. Its actual skinned bones
            // point at the scene rig; all the authored mesh/material/blendshape
            // customization on the selected character prefab remains intact.
            offset = profile != null ? profile.seatOffset : Vector3.zero;
            scale = Vector3.Scale(model.transform.localScale, profile != null ? profile.modelScale : Vector3.one);
            model.transform.SetParent(visitorRig, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;
            ApplyProfile();
            return true;
        }

        public void AttachFallback(GameObject model)
        {
            // An incompatible model keeps its own appearance and seated pose.
            // It can still follow whole-visitor positioning and room motions.
            if (model != null && visitorRig != null) model.transform.SetParent(visitorRig, true);
        }

        public bool TryPlay(ConsultationMotionAsset motion, out string error)
        {
            Initialize();
            RemoveProfile();
            try { return player.TryPlay(motion, out error); }
            finally { ApplyProfile(); }
        }

        public void Tick(float deltaTime)
        {
            if (player?.Active == null) return;
            RemoveProfile();
            try { player.Tick(deltaTime); }
            finally { ApplyProfile(); }
        }

        internal void SyncAttachments() => appearance?.SynchronizeAttachments();

        public void StopMotion()
        {
            RemoveProfile(); player?.Stop(); ApplyProfile();
        }

        public void ClearAppearance()
        {
            RemoveProfile(); player?.Stop();
            appearance = null; offset = Vector3.zero; scale = Vector3.one;
        }

        // Profile offsets and scale are applied on top of the authored motion,
        // never recorded into its tracks. Undo this overlay before each sample
        // so neither a loop nor a new visitor accumulates the customization.
        private void RemoveProfile()
        {
            if (!profileApplied || visitorRig == null) return;
            visitorRig.localPosition = authoredPosition; visitorRig.localScale = authoredScale;
            appearance?.RemoveShape();
            profileApplied = false;
        }

        private void ApplyProfile()
        {
            if (appearance == null || visitorRig == null || profileApplied) return;
            authoredPosition = visitorRig.localPosition; authoredScale = visitorRig.localScale;
            Vector3 authoredHips = hips != null ? hips.position : visitorRig.position;
            appearance.ApplyShape();
            visitorRig.localScale = Vector3.Scale(authoredScale, scale);
            // Keep the seated hip anchor when scaling a visitor.
            visitorRig.position += authoredHips - (hips != null ? hips.position : visitorRig.position) + offset;
            profileApplied = true;
            appearance.SynchronizeAttachments();
        }

        private void OnDestroy() => ClearAppearance();
    }
}
