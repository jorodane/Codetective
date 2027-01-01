using Codetective.Presentation;
using System.Collections;
using System.Linq;
using Codetective.CameraViews;
using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    /// <summary>Present arrival, dialogue and departure on one shared room skeleton.</summary>
    public sealed class ClinicVisitPresentation : MonoBehaviour
    {
        [SerializeField] private GameObject patientPrefab;
        [SerializeField] private Transform seatAnchor;
        [Tooltip("The hidden, posed scene character used to seat each visitor.")]
        [SerializeField] private Transform seatPoseReference;
        [SerializeField] private ConsultationMotionStage motionStage;
        [SerializeField, Min(0.1f)] private float closingSeconds = 2.4f;
        private GameObject actor;
        private Transform cupTemplate;
        private System.Action<HoldableItem> receive;
        private VisitorHandoff handoff;
        private VisitorPresence presence;
        private VisitorEntrance entrance;
        internal HandoffGlint GiftGlint => presence?.Glint ?? default;
        internal HandoffGlint CupGlint => handoff?.Glint ?? default;

        internal void ReactToOffer(ItemCarryController carry, bool accepted, bool cup, string reply, float duration)
        {
            if (presence == null || !PresentationMotion.Enabled) return;
            if (accepted && cup) handoff?.ReceiveCup(carry.ReleasePoint);
            Transform prop = accepted && !cup && presence.Hand != null ? carry.CopyVisual(carry.HeldItem) : null;
            presence.Respond(accepted, prop, prop != null ? prop.position : Vector3.zero, reply, duration, cup);
        }
        private bool sharedRig;
        private float tempo = 1;
        private VisitorManner manner;
        private bool settling;
        private ConsultationLine farewell;
        private float closingElapsed;

        internal void BindItems(Transform cup, System.Action<HoldableItem> onDrop)
        { cupTemplate = cup; receive = onDrop; }

        private Material standInMaterial;
        private ProfileCatalog profiles;
        private DialoguePresentationDefinition dialoguePresentation;
        private SceneTransitionController transitions;
        private string shownProfile;
        private string motionVisitId;
        private ConsultationLine motionLine;
        public bool IsRunning { get; private set; }
        public string ShownProfileId => shownProfile;
        private Vector3 Seat => seatPoseReference != null ? seatPoseReference.position : seatAnchor != null ? seatAnchor.position : new Vector3(-0.35f, 0.1f, 0.13f);
        public void Configure(ProfileCatalog catalog, SceneTransitionController presentation, DialoguePresentationDefinition dialogue = null)
        { profiles = catalog; transitions = presentation; dialoguePresentation = dialogue; }
        public void Initialize(KernelRuntime runtime)
        {
            if (motionStage != null) motionStage.Initialize();
            else if (seatPoseReference != null) seatPoseReference.gameObject.SetActive(false);
            AppointmentProgress visit = runtime.CurrentAppointment;
            if (visit != null && visit.phase != VisitPhase.Arriving &&
                (visit.phase != VisitPhase.Departing || !runtime.SecurityIntervention))
                Show(visit.profileId);
            SyncMotion(runtime, 0);
        }
        private void Show(string id)
        {
            if (actor != null && shownProfile == id) { actor.SetActive(true); return; }
            Hide();
            CharacterProfileAsset profile = profiles != null ? profiles.Character(id) : null;
            manner = profile != null && profile.applySeatedPose ? profile.manner : default;
            tempo = profile != null ? profile.gestureTempo : 1;
            GameObject prefab = profile != null && profile.modelPrefab != null ? profile.modelPrefab : patientPrefab;
            if (prefab != null) actor = Instantiate(prefab, transform);
            else
            {
                actor = new GameObject("UnassignedPatientModel"); actor.transform.SetParent(transform, false);
                if (standInMaterial == null) { standInMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")); standInMaterial.color = new Color(0.22f, 0.25f, 0.23f); }
                Part("Torso", PrimitiveType.Capsule, new Vector3(0, 0.74f, 0), new Vector3(0.43f, 0.30f, 0.30f));
                Part("Head", PrimitiveType.Sphere, new Vector3(0, 1.17f, 0), new Vector3(0.24f, 0.28f, 0.24f));
            }
            shownProfile = id; actor.name = "Patient_" + id;
            ProfileModelUtility.Prepare(actor);
            ProfileModelUtility.Dress(actor, profile);
            if (motionStage != null && prefab != null && (profile == null || profile.applySeatedPose))
            {
                if (motionStage.TryAttach(actor, profile, out string error)) { sharedRig = true; actor.SetActive(true); return; }
                Debug.LogWarning("상담 인물 " + id + " · " + error + " (기존 모델 배치 사용)", this);
            }
            Vector3 offset = profile != null ? profile.seatOffset : Vector3.zero;
            Vector3 seat = Seat + offset;
            Quaternion rotation = seatPoseReference != null ? seatPoseReference.rotation : Quaternion.Euler(profile != null ? profile.modelEuler : new Vector3(0, 180, 0));
            actor.transform.SetPositionAndRotation(seat, rotation);
            if (profile != null) actor.transform.localScale = Vector3.Scale(actor.transform.localScale, profile.modelScale);
            if ((profile == null || profile.applySeatedPose) && !ProfileModelUtility.CopySeatPose(actor, seatPoseReference, offset))
                ProfileModelUtility.Seat(actor, profile, seat);
            if (motionStage != null) motionStage.AttachFallback(actor);
            actor.SetActive(true);
        }

        internal void Hide() => ClearVisitor(true);

        private void ClearVisitor(bool restoreCup)
        {
            handoff?.Clear(restoreCup);
            entrance?.Restore();
            entrance = null;
            presence?.Restore();
            presence?.ReleaseGift();
            presence = null;
            settling = false;
            farewell = null;
            handoff = null;
            sharedRig = false;
            if (motionStage != null) motionStage.ClearAppearance();
            motionLine = null; motionVisitId = null;
            if (actor != null) { actor.SetActive(false); ProfileModelUtility.Dispose(actor); }
            actor = null; shownProfile = null;
        }

        public void SyncMotion(KernelRuntime runtime, float deltaTime)
        {
            if (entrance != null) return;
            handoff?.BeforeMotion();
            presence?.Restore();
            var previous = motionLine;
            var visit = runtime.CurrentAppointment;
            SampleMotion(runtime, visit, deltaTime);
            if (actor == null) return;
            if ((PresentationMotion.Enabled || manner.customSeat) && presence == null)
            {
                presence = new VisitorPresence(sharedRig ? motionStage.SkeletonRoot.gameObject : actor,
                    actor, shownProfile, tempo, manner, settling);
                // Journal entries exclude the current appointment and missed visits.
                presence.StartVisit(runtime.CompletedConsultationsFor(shownProfile).Count(),
                    Mathf.Max(0, (visit?.heardLines?.Length ?? 0) - 1));
            }
            bool leaving = visit?.phase == VisitPhase.Departing ||
                (visit?.phase == VisitPhase.Closing && closingElapsed >= closingSeconds - .5f);
            presence?.Sample(deltaTime, previous != motionLine, motionLine, handoff?.Sip ?? 0,
                KernelRuntime.IsCoffeeCup(runtime.GuestCup), leaving, motionStage?.ActiveMotion);
            if (receive != null && handoff == null && (runtime.CanOfferToGuest || KernelRuntime.IsCoffeeCup(runtime.GuestCup)))
                handoff = new VisitorHandoff(sharedRig ? motionStage.SkeletonRoot.gameObject : actor,
                    cupTemplate, receive, runtime.CurrentAppointment.patientName);
            handoff?.AfterMotion(runtime, deltaTime);
            motionStage?.SyncAttachments();
        }

        private void SampleMotion(KernelRuntime runtime, AppointmentProgress visit, float deltaTime)
        {
            ConsultationLine line = visit?.phase == VisitPhase.Talking ? runtime.CurrentConsultation : null;
            if (visit?.phase == VisitPhase.Closing)
            {
                closingElapsed += deltaTime;
                if (visit.outcome == VisitOutcome.Completed)
                    line = farewell ??= new ConsultationLine { sentence = runtime.VisitPresentationText };
            }
            else closingElapsed = 0;
            if (motionVisitId == visit?.id && ReferenceEquals(motionLine, line))
            { if (line != null) motionStage?.Tick(deltaTime); return; }

            motionStage?.StopMotion();
            motionVisitId = visit?.id; motionLine = line;
            if (motionStage == null || line == null || actor == null || string.IsNullOrWhiteSpace(line.motionId)) return;
            ConsultationMotionAsset motion = dialoguePresentation != null ? dialoguePresentation.Motion(line.motionId) : null;
            if (motion == null) Debug.LogWarning("등록되지 않은 상담 모션: " + line.motionId, this);
            else if (!motionStage.TryPlay(motion, out string error)) Debug.LogWarning(error, this);
        }
        private void Part(string name, PrimitiveType type, Vector3 position, Vector3 scale)
        {
            GameObject part = GameObject.CreatePrimitive(type); part.name = name; part.transform.SetParent(actor.transform, false);
            part.transform.localPosition = position; part.transform.localScale = scale;
            part.GetComponent<Renderer>().sharedMaterial = standInMaterial; part.GetComponent<Collider>().enabled = false;
        }
        private void BeginWalk(bool entering)
        {
            if (!sharedRig || !PresentationMotion.Enabled) return;
            var walk = new VisitorEntrance(motionStage.SkeletonRoot);
            if (!walk.Ready) return;
            settling = entering;
            entrance = walk;
            entrance.Sample(entering ? 0 : 1, entering);
            motionStage.SyncAttachments();
        }

        private IEnumerator Walk(KernelRuntime runtime, bool entering)
        {
            float duration = 3f / Mathf.Clamp(tempo, .85f, 1.15f);
            for (float time = 0; entrance != null && PresentationMotion.Enabled && time < duration; time += Time.unscaledDeltaTime)
            {
                handoff?.BeforeMotion();
                float t = time / duration;
                entrance.Sample(entering ? t : 1 - t, entering);
                handoff?.AfterMotion(runtime, Time.unscaledDeltaTime);
                motionStage.SyncAttachments();
                yield return null;
            }
        }

        public IEnumerator Play(KernelRuntime runtime, AppointmentProgress visit)
        {
            IsRunning = true;
            try
            {
                if (visit.phase == VisitPhase.Closing)
                    yield return SceneTransitionController.Hold(closingSeconds);
                else
                {
                    handoff?.BeforeMotion();
                    presence?.Restore();
                    motionStage?.StopMotion();
                    bool entering = visit.phase == VisitPhase.Arriving;
                    void Swap()
                    {
                        if (!entering) { Hide(); return; }
                        Show(visit.profileId);
                        BeginWalk(true);
                    }
                    if (!entering)
                    {
                        presence?.ReleaseGift();
                        BeginWalk(false);
                        if (entrance != null) yield return Walk(runtime, false);
                    }
                    if (transitions != null)
                        yield return transitions.Play(transitions.Settings?.visit, TransitionStyle.TerminalFade, Swap);
                    else Swap();
                    if (entering && entrance != null) yield return Walk(runtime, true);
                }
                EndWalk();
                runtime.AdvanceVisitPresentation(visit.id, visit.phase);
                SyncMotion(runtime, 0);
            }
            finally { EndWalk(); IsRunning = false; }
        }

        private void EndWalk()
        {
            if (entrance == null) return;
            handoff?.BeforeMotion();
            entrance.Restore();
            entrance = null;
            motionStage.SyncAttachments();
        }
        private void OnDestroy() { ClearVisitor(false); ProfileModelUtility.Dispose(standInMaterial); }
    }
}
