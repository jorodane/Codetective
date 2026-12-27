using System;
using UnityEngine;

namespace Codetective.Gameplay
{
    public enum ConsultationMotionPlayback { HoldLastPose, Loop, ReturnToIdle }

    // The native Animation window is the authoring surface; only these explicit
    // transform curves are exported, so a room motion cannot accidentally
    // drive a gameplay script, material, or the player camera.
    public enum ConsultationMotionChannel
    {
        PositionX, PositionY, PositionZ,
        RotationX, RotationY, RotationZ, RotationW,
        EulerX, EulerY, EulerZ,
        ScaleX, ScaleY, ScaleZ
    }

    [Serializable]
    public sealed class ConsultationMotionCurve
    {
        public string path;
        public ConsultationMotionChannel channel;
        public AnimationCurve curve;

        public static bool TryChannel(string property, out ConsultationMotionChannel channel)
        {
            channel = default;
            if (string.IsNullOrEmpty(property)) return false;
            int dot = property.LastIndexOf('.');
            if (dot < 0 || dot != property.Length - 2) return false;
            int axis = "xyzw".IndexOf(property[dot + 1]);
            if (axis < 0) return false;
            string prefix = property.Substring(0, dot);
            int first;
            switch (prefix)
            {
                case "m_LocalPosition": case "localPosition": first = (int)ConsultationMotionChannel.PositionX; break;
                case "m_LocalRotation": case "localRotation": first = (int)ConsultationMotionChannel.RotationX; break;
                case "localEulerAnglesRaw": case "localEulerAnglesBaked": case "localEulerAngles": case "m_LocalEulerAngles":
                    first = (int)ConsultationMotionChannel.EulerX; break;
                case "m_LocalScale": case "localScale": first = (int)ConsultationMotionChannel.ScaleX; break;
                default: return false;
            }
            if (axis == 3 && first != (int)ConsultationMotionChannel.RotationX) return false;
            channel = (ConsultationMotionChannel)(first + axis);
            return true;
        }
    }

    [CreateAssetMenu(menuName = "Codetective/Story/Consultation Motion", fileName = "ConsultationMotion")]
    public sealed class ConsultationMotionAsset : ScriptableObject
    {
        [Tooltip("Stable ID stored in consultation graphs. It must be unique in the motion library.")]
        public string motionId = "motion_" + Guid.NewGuid().ToString("N");
        public string displayName;
        [Tooltip("A transform animation authored on the ConsultationStage root in the office scene.")]
        public AnimationClip clip;
        public ConsultationMotionPlayback playback = ConsultationMotionPlayback.HoldLastPose;
        [Tooltip("Euler 각도의 0을 현재 자세로 사용합니다. 고개, 시선 등 작은 동작에 적합합니다.")]
        public bool relativeEuler;
        [Min(0.01f)] public float speed = 1;

        // Rebuilt automatically by the editor whenever the source clip changes.
        [HideInInspector] public float duration;
        [HideInInspector] public ConsultationMotionCurve[] curves = Array.Empty<ConsultationMotionCurve>();
        [HideInInspector] public string bindingError;

        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public bool IsReady => clip != null && !string.IsNullOrWhiteSpace(motionId) && string.IsNullOrEmpty(bindingError) &&
            curves != null && curves.Length > 0 && duration >= 0 && !float.IsNaN(duration) && !float.IsInfinity(duration);
    }
}
