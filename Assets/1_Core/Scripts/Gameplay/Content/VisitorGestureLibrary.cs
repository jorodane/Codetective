using System;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    // One target on the seated rig. Body angles are offsets from the person's
    // own pose. A wrist target replaces that hand only, in the Hips frame.
    [Serializable]
    public struct VisitorGestureKey
    {
        [Min(0)] public float time;
        public Vector3 torso, gaze;
        [Tooltip("골반 기준 위치(m). 0, 0, 0이면 이 손은 원래 위치를 유지합니다.")]
        public Vector3 leftWrist, rightWrist;
        public Vector3 leftHand, rightHand;
        [Tooltip("손가락을 구부리는 각도와 왼쪽 검지를 펴는 각도")]
        public float curl, point;
    }

    [Serializable]
    public sealed class VisitorGesture
    {
        public string id, title;
        [Tooltip("상황에 맞는 대사에서만 지정하고 자동 선택에서는 제외합니다.")]
        public bool cueOnly;
        [Min(.1f)] public float duration = 1.6f;
        [Tooltip("초 단위로 오름차순 지정합니다. 시작과 끝은 인물의 기본 자세로 자동 연결합니다. 착석 자세는 첫 키만 사용합니다.")]
        public VisitorGestureKey[] keys = Array.Empty<VisitorGestureKey>();

        public bool HasPose => keys != null && keys.Length > 0 && duration > 0;
        public static VisitorGesture Find(VisitorGesture[] pool, string id)
        {
            if (pool == null || string.IsNullOrEmpty(id)) return null;
            foreach (var action in pool)
                if (action != null && action.id == id && action.HasPose) return action;
            return null;
        }
    }

    // All transient state lives on the visitor, never on this shared asset.
    [CreateAssetMenu(menuName = "Codetective/Profiles/Visitor Gesture Library", fileName = "VisitorGestures")]
    public sealed class VisitorGestureLibrary : ScriptableObject
    {
        [Header("Shared actions")]
        public VisitorGesture[] seats = Array.Empty<VisitorGesture>();
        public VisitorGesture[] idle = Array.Empty<VisitorGesture>();
        public VisitorGesture[] speaking = Array.Empty<VisitorGesture>();
        public VisitorGesture[] listening = Array.Empty<VisitorGesture>();

        [Header("Expression accents")]
        public VisitorGesture neutral, warm, worried, pensive, curious, firm;

        [Header("Handoffs")]
        public VisitorGesture receive, decline, takeCoffee, declineCoffee;

        public VisitorGesture Expression(ConsultationEmotion emotion) => emotion switch
        {
            ConsultationEmotion.Warm => warm,
            ConsultationEmotion.Worried => worried,
            ConsultationEmotion.Pensive => pensive,
            ConsultationEmotion.Curious => curious,
            ConsultationEmotion.Firm => firm,
            _ => neutral
        };

        public VisitorGesture Offer(bool accepted, bool coffee) =>
            coffee ? (accepted ? takeCoffee : declineCoffee) : (accepted ? receive : decline);
    }

    [Serializable]
    public struct VisitorActionRef
    {
        public string id;
    }

    [Serializable]
    public sealed class VisitorRoutine
    {
        public VisitorGestureLibrary library;
        [Tooltip("집중할 때와 익숙해졌을 때의 착석 자세")]
        public VisitorActionRef focused, familiar;
        [Tooltip("이 인물만 사용하는 말버릇. 공용 동작과 번갈아 재생합니다.")]
        public VisitorGesture[] personal = Array.Empty<VisitorGesture>();
        public VisitorActionRef[] idle = Array.Empty<VisitorActionRef>();
        public VisitorActionRef[] speaking = Array.Empty<VisitorActionRef>();
        public VisitorActionRef[] listening = Array.Empty<VisitorActionRef>();
        [Range(.5f, 1.3f)] public float intensity = 1;
        [Range(1, 8)] public float pauseBetweenActions = 3;

        public VisitorGesture SpeechGesture(string id) => VisitorGesture.Find(personal, id) ??
            (library == null ? null : VisitorGesture.Find(library.speaking, id));
    }
}
