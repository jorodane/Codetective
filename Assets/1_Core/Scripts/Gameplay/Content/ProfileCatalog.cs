using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    public enum KeepsakeShape
    {
        [InspectorName("종이배")] PaperBoat = 0,
        [InspectorName("벙어리장갑 책갈피")] Mitten = 1,
        [InspectorName("극장 초대권")] Tickets = 2,
        [InspectorName("뜨개 컵받침")] Coaster = 3,
        [InspectorName("냅킨에 적은 조리법")] Recipe = 4
    }

    // Personal effects have no investigation schema or terminal identity.
    [Serializable]
    public sealed class ClinicKeepsake
    {
        public string id;
        [InspectorName("사건 번호"), Min(1)] public int caseNumber = 1;
        [InspectorName("이름")] public string title;
        [InspectorName("직접 만든 모형"), Tooltip("비워 두면 아래의 모양과 문구로 만듭니다.")] public GameObject modelPrefab;
        [InspectorName("모양")] public KeepsakeShape shape;
        [InspectorName("앞면 문구")] public string front;
        [InspectorName("뒷면 문구")] public string back;
        [InspectorName("손에 들었을 때"), TextArea] public string description;
    }

    [CreateAssetMenu(menuName = "Codetective/Profiles/Catalog", fileName = "ProfileCatalog")]
    public sealed class ProfileCatalog : ScriptableObject
    {
        public CharacterProfileAsset[] characters = Array.Empty<CharacterProfileAsset>();
        public ToolProfileAsset[] tools = Array.Empty<ToolProfileAsset>();
        [InspectorName("상담 기념품")] public ClinicKeepsake[] keepsakes = Array.Empty<ClinicKeepsake>();
        public ClinicKeepsake Keepsake(string id) => keepsakes?.FirstOrDefault(k => k != null && k.id == id);
        public IEnumerable<VisualProfileAsset> All => (characters ?? Array.Empty<CharacterProfileAsset>()).Cast<VisualProfileAsset>()
            .Concat(tools ?? Array.Empty<ToolProfileAsset>()).Where(p => p != null);
        public CharacterProfileAsset Character(string id) => characters?.FirstOrDefault(p => p != null && p.Id == id);
        public VisualProfileAsset Find(string id) => All.FirstOrDefault(p => p.Id == id);
        public void Validate()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (VisualProfileAsset profile in All)
                if (string.IsNullOrWhiteSpace(profile.Id) || !ids.Add(profile.Id)) throw new CommandException("프로필 ID가 비어 있거나 중복됩니다: " + profile.Id);
            foreach (var gift in keepsakes ?? Array.Empty<ClinicKeepsake>())
                if (gift == null || !CommandParser.IsIdentifier(gift.id) || !ids.Add(gift.id) || gift.caseNumber < 1 ||
                    string.IsNullOrWhiteSpace(gift.title) || !Enum.IsDefined(typeof(KeepsakeShape), gift.shape))
                    throw new CommandException("상담 기념품의 ID, 사건 번호, 이름과 모양을 확인하세요. " + gift?.id);
        }
        public void ApplyDescriptions(KernelRuntime runtime)
        {
            Validate();
            foreach (VisualProfileAsset profile in All)
            {
                Entity target = runtime.Entity(profile.Id);
                if (target != null && !string.IsNullOrWhiteSpace(profile.description) && target.FindVariable("description") != null)
                    target.SetValue("description", Datum.Text(profile.description));
            }
        }
    }
}
