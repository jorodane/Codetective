using UnityEngine;
using UnityEngine.Events;

namespace Codetective.CameraViews
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class CameraAngleController : MonoBehaviour
    {
        [SerializeField] private CameraAngleSet angleSet;
        [Tooltip("Optional coordinate frame for all angle positions and rotations. Empty means world space.")]
        [SerializeField] private Transform angleOrigin;
        [SerializeField] private bool applyInitialAngleOnStart = true;
        [SerializeField] private bool useUnscaledTime = true;
        [SerializeField] private UnityEvent onTransitionStarted = new UnityEvent();
        [SerializeField] private UnityEvent onTransitionCompleted = new UnityEvent();

        private Camera controlledCamera;
        private CameraAngleTransition transition;
        private CameraAnglePreset activeAngle;
        private float framingAspect;

        public CameraAngleSet AngleSet => angleSet;
        public Transform AngleOrigin => angleOrigin;
        public Camera ControlledCamera => controlledCamera != null ? controlledCamera :
            controlledCamera = GetComponent<Camera>();
        public CameraAnglePreset ActiveAngle => activeAngle;
        public bool IsTransitioning => transition != null;
        public bool PauseTransitions { get; set; }

        private void Start()
        {
            if (applyInitialAngleOnStart && activeAngle == null && angleSet != null)
                TryGoToIndex(angleSet.InitialIndex, true);
        }

        private void LateUpdate()
        {
            if (transition == null)
            {
                // Menus pause motion but can still change resolution.
                if (activeAngle != null && !Mathf.Approximately(framingAspect, ControlledCamera.aspect))
                {
                    float aspect = ControlledCamera.aspect;
                    ApplyPose(activeAngle.ReframePose(CapturePose(), framingAspect, aspect),
                        activeAngle.Reframe(ControlledCamera.fieldOfView, framingAspect, aspect));
                    framingAspect = aspect;
                }
                return;
            }
            if (PauseTransitions) return;

            // Snapshot the reference: completion listeners may request another angle.
            CameraAngleTransition current = transition;
            current.Step(useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime);
            ApplyPose(current.CurrentPose, current.CurrentFieldOfView);
            if (current.IsComplete)
            {
                transition = null;
                onTransitionCompleted.Invoke();
            }
        }

        private void OnDisable() => transition = null;

        public void GoToIndex(int index)
        {
            if (!TryGoToIndex(index))
                Debug.LogWarning($"Camera angle index {index} is not registered.", this);
        }

        public void GoToId(string id)
        {
            if (angleSet == null || !TryGoToIndex(angleSet.FindId(id)))
                Debug.LogWarning($"Camera angle ID '{id}' is missing or ambiguous.", this);
        }

        public void GoToPreset(CameraAnglePreset preset)
        {
            if (preset != null && angleSet != null)
                GoToIndex(angleSet.IndexOf(preset));
        }

        public void NextAngle()
        {
            if (angleSet != null)
                GoToIndex(angleSet.NextIndex(angleSet.IndexOf(activeAngle), 1));
        }

        public void PreviousAngle()
        {
            if (angleSet != null)
                GoToIndex(angleSet.NextIndex(angleSet.IndexOf(activeAngle), -1));
        }

        public void SnapToIndex(int index) => TryGoToIndex(index, true);

        public bool TryGoToIndex(int index, bool instant = false)
            => TryGoToIndex(index, instant, -1, null);
        public bool TryGoToIndex(int index, bool instant, float durationOverride, AnimationCurve curveOverride)
        {
            CameraAnglePreset preset = angleSet != null ? angleSet.Get(index) : null;
            if (preset == null || (angleOrigin != null &&
                                  (angleOrigin == transform || angleOrigin.IsChildOf(transform))))
                return false;

            framingAspect = ControlledCamera.aspect;
            var next = new CameraAngleTransition(CapturePose(), ControlledCamera.fieldOfView, preset,
                durationOverride, curveOverride, framingAspect);
            activeAngle = preset;
            transition = next;
            if (Application.isPlaying)
                onTransitionStarted.Invoke();
            if (transition != next)
                return true; // A listener interrupted or cancelled this request.

            if (instant || !Application.isPlaying || next.IsComplete || !isActiveAndEnabled)
            {
                ApplyPose(preset.PoseFor(framingAspect), preset.FieldOfViewFor(framingAspect));
                transition = null;
                if (Application.isPlaying)
                    onTransitionCompleted.Invoke();
            }
            return true;
        }

        public Pose CapturePose()
        {
            return angleOrigin == null ? new Pose(transform.position, transform.rotation) :
                new Pose(angleOrigin.InverseTransformPoint(transform.position),
                    Quaternion.Inverse(angleOrigin.rotation) * transform.rotation);
        }

        /// <summary>Restore an interrupted view exactly. System menus never resume a camera blend.</summary>
        public void RestoreView(Pose pose, float fieldOfView, CameraAnglePreset angle, float savedAspect = 0f)
        {
            transition = null;
            activeAngle = angle;
            framingAspect = ControlledCamera.aspect;
            if (angle != null && savedAspect > 0f)
                pose = angle.ReframePose(pose, savedAspect, framingAspect);
            ApplyPose(pose, angle != null ? angle.Reframe(fieldOfView, savedAspect, framingAspect) : fieldOfView);
        }

        private void ApplyPose(Pose pose, float fov)
        {
            if (angleOrigin != null)
                pose = new Pose(angleOrigin.TransformPoint(pose.position), angleOrigin.rotation * pose.rotation);
            transform.SetPositionAndRotation(pose.position, pose.rotation);
            ControlledCamera.fieldOfView = fov;
        }
    }
}
