using System;
using UnityEngine;

namespace Codetective.Gameplay
{
    public enum SpeakingHabit
    {
        [InspectorName("없음")] None = 0,
        [InspectorName("양손으로 저울질하기")] WeighOptions = 1,
        [InspectorName("손가락으로 세기")] TickOffList = 2,
        [InspectorName("손바닥 펼치기")] OpenPalm = 3,
        [InspectorName("손목 쓸기")] SmoothCuff = 4,
        [InspectorName("상대 반응 살피기")] StudyListener = 5,
        [InspectorName("손 내젓기")] SweepAside = 6,
        [InspectorName("무릎 두드리기")] TapCount = 7,
        [InspectorName("손목 내려다보기")] CheckWrist = 8,
        [InspectorName("매듭 당기기")] TightenKnot = 9,
        [InspectorName("손 비비기")] WarmHands = 10
    }

    [Serializable]
    public struct VisitorHandRest
    {
        [Tooltip("허벅지 위 손목 위치. 골반에서 무릎까지의 비율입니다.")]
        [Range(.35f, .85f)] public float alongThigh;
        [Tooltip("허벅지 뼈에서 손목 중심까지의 높이(m). 옷의 두께도 포함합니다.")]
        [Range(.08f, .2f)] public float height;
        [Tooltip("팔걸이에 얹을 손목의 골반 기준 위치(m). 0이면 허벅지에 얹습니다.")]
        public Vector3 armrest;
    }

    // Angles in degrees. Wrist targets are metres from Hips in the seated
    // character's frame, independent of the room and camera orientations.
    [Serializable]
    public struct VisitorManner
    {
        [Tooltip("이 인물의 착석 자세와 말할 때의 손짓을 사용합니다.")]
        public bool customSeat;
        [Tooltip("공용 착석 자세에서 상체를 숙이거나 돌리고 옆으로 기울이는 각도")]
        public Vector3 torso;
        [Tooltip("상체가 기울어져도 유지할 고개 각도")]
        public Vector3 gaze;
        [Range(-16, 16)] public float leftKnee;
        [Range(-16, 16)] public float rightKnee;
        public VisitorHandRest leftRest, rightRest;
        [Tooltip("손목 뼈에서 펼친 손바닥 표면까지의 거리(m). 물건을 받을 때 사용합니다.")]
        [Range(.015f, .04f)] public float palmDepth;
        [Tooltip("손짓 중 골반 기준 손목 위치 (m). X는 인물의 오른쪽, Y는 위, Z는 앞")]
        public Vector3 leftWrist, rightWrist;
        [Tooltip("손끝이 향하는 각도와 손바닥의 기울기")]
        public Vector3 leftHand, rightHand;
        public SpeakingHabit habit;
        [Tooltip("문장 끝에서 쉬는 시간(초). 전체 속도는 Gesture Tempo를 따릅니다.")]
        [Range(.12f, .65f)] public float sentencePause;
        public VisitorRoutine routine;
    }
}
