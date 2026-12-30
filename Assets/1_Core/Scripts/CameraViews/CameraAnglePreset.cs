using UnityEngine;

namespace Codetective.CameraViews
{
    [CreateAssetMenu(menuName = "Codetective/Camera/Angle Preset", fileName = "CameraAngle")]
    public sealed class CameraAnglePreset : ScriptableObject
    {
        [SerializeField] private string angleId;
        [Tooltip("Position in world space, or relative to the controller's optional Angle Origin.")]
        [SerializeField] private Vector3 position;
        [Tooltip("Euler rotation in degrees, in the same space as Position.")]
        [SerializeField] private Vector3 eulerAngles;
        [SerializeField, Range(1f, 179f)] private float fieldOfView = 60f;
        [Tooltip("Below this aspect ratio, preserve the authored horizontal coverage. Zero keeps vertical FOV fixed.")]
        [SerializeField, Min(0f)] private float fitHorizontalBelowAspect;
        [Tooltip("Fallback movement time when no presentation transition is configured. Zero changes the view immediately.")]
        [SerializeField, Min(0f)] private float transitionDuration = 0.65f;
        [SerializeField] private AnimationCurve blendCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("Entry effect. Empty uses Presentation Settings / Default Angle, then the angle's own interpolation.")]
        [SerializeField] private TransitionPreset transition;
        [Tooltip("Effect used when returning from this angle to the overview. Empty uses Presentation Settings / Default Return.")]
        [SerializeField] private TransitionPreset exitTransition;

        public string Id => string.IsNullOrWhiteSpace(angleId) ? name : angleId.Trim();
        public Pose Pose => new Pose(position, Quaternion.Euler(eulerAngles));
        public float FieldOfView => Mathf.Clamp(fieldOfView, 1f, 179f);

        public float FieldOfViewFor(float aspect) => Reframe(FieldOfView, fitHorizontalBelowAspect, aspect);

        // Also works for a saved pose partway through a camera move.
        internal float Reframe(float verticalFov, float fromAspect, float toAspect)
        {
            float from = Mathf.Min(fromAspect, fitHorizontalBelowAspect);
            float to = Mathf.Min(toAspect, fitHorizontalBelowAspect);
            if (from <= 0f || to <= 0f || Mathf.Approximately(from, to)) return verticalFov;
            float halfHeight = Mathf.Tan(verticalFov * 0.5f * Mathf.Deg2Rad) * from / to;
            return Mathf.Clamp(2f * Mathf.Atan(halfHeight) * Mathf.Rad2Deg, 1f, 179f);
        }

        public float TransitionDuration => Mathf.Max(0f, transitionDuration);
        public AnimationCurve BlendCurve => blendCurve;
        public TransitionPreset Transition => transition;
        public TransitionPreset ExitTransition => exitTransition;
    }
}
