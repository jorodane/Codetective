using UnityEngine;

namespace Codetective.Gameplay
{
    public enum ClinicItemShape
    {
        [InspectorName("미지정")] Unassigned = 0,
        [InspectorName("통근증")] Pass = 1,
        [InspectorName("황동 열쇠")] BrassKey = 2,
        [InspectorName("강철 열쇠")] SteelKey = 3,
        [InspectorName("드라이버 손잡이")] DriverHandle = 4,
        [InspectorName("일자 심")] FlatBit = 5,
        [InspectorName("십자 심")] CrossBit = 6,
        [InspectorName("일자 드라이버")] FlatDriver = 7,
        [InspectorName("십자 드라이버")] CrossDriver = 8
    }

    [CreateAssetMenu(menuName = "Codetective/Profiles/Tool", fileName = "ToolProfile")]
    public sealed class ToolProfileAsset : VisualProfileAsset
    {
        [InspectorName("상담소 모형"), Tooltip("Model Prefab을 지정하지 않은 경우에 사용할 모양")]
        public ClinicItemShape deskShape;
        [InspectorName("각인 문구")] public string marking;
        [InspectorName("실물 설명"), TextArea] public string deskDescription;
    }
}
