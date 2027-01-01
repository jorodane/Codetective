using System;
using System.Linq;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    [CreateAssetMenu(menuName = "Codetective/Operations/Scenario", fileName = "KernelScenario")]
    public sealed class KernelScenarioDefinition : ScriptableObject
    {
        [Tooltip("저장 기록에 남기는 고정 ID. ID 도입 전 시나리오는 비워 둡니다.")]
        public string campaignId = "";
        public KernelScenarioDefinition[] previousCampaigns = Array.Empty<KernelScenarioDefinition>();

        public KernelScenarioDefinition ForSave(string savedId)
        {
            // Old slots predate campaign IDs. Only the original campaign has an empty ID.
            string id = savedId ?? "";
            if ((campaignId ?? "") == id) return this;
            return previousCampaigns.FirstOrDefault(p => p != null && (p.campaignId ?? "") == id)
                ?? throw new CommandException("이 저장 기록에 필요한 시나리오를 찾을 수 없습니다.");
        }

        [Min(0.1f)] public float secondsPerGameMinute = 2f;
        public CommandLocale commandLanguage = CommandLocale.Korean;
        [Tooltip("Empty uses the World's Display Language (or ko without a World). Independent of Command Language.")]
        public string displayLanguage = "";
        public ContentTextTableAsset[] textTables = Array.Empty<ContentTextTableAsset>();
        public TerminalConversationAsset[] terminalConversations = Array.Empty<TerminalConversationAsset>();
        public ConsultationLine[] consultation = Array.Empty<ConsultationLine>();
        public EntitySchemaAsset[] schemas = Array.Empty<EntitySchemaAsset>();
        public EntityInstanceAsset[] instances = Array.Empty<EntityInstanceAsset>();
        public WorldDefinition worldData;
        public CodeCaseAsset[] cases = Array.Empty<CodeCaseAsset>();
        [Tooltip("Resources 폴더 아래 .codecase 경로. 확장자 없이 캠페인 순서대로 등록합니다.")]
        public string[] campaignCases = Array.Empty<string>();
        public EntityDefinition[] additionalObjects = Array.Empty<EntityDefinition>();
        public StoryMailAsset[] mail = Array.Empty<StoryMailAsset>();
        public NewspaperArticleAsset[] newspaper = Array.Empty<NewspaperArticleAsset>();
        public StoryEffects initialStoryState = new StoryEffects();
        public ConsultationPoolAsset[] consultationPools = Array.Empty<ConsultationPoolAsset>();
        public ClinicDayPlanAsset[] clinicDays = Array.Empty<ClinicDayPlanAsset>();
        [Tooltip("조건을 충족하면 예약 사이에 한 번 방문합니다. 상담 그래프와 효과는 일반 일정처럼 편집합니다.")]
        public ClinicDayPlanAsset[] storyVisits = Array.Empty<ClinicDayPlanAsset>();
        public string storyStartFact = "";
        public PresentationSettings presentation;
        public ProfileCatalog profiles;
        public string[] initialDiscoveries = Array.Empty<string>();
        public ObservationDefinition[] initialObservations = Array.Empty<ObservationDefinition>();
        public WorldScheduleEntry[] worldEvents = Array.Empty<WorldScheduleEntry>();

        public CodeCaseDocument[] ReadCaseDocuments() =>
            (cases ?? Array.Empty<CodeCaseAsset>()).Where(asset => asset != null)
                .Concat((campaignCases ?? Array.Empty<string>()).Select(path => Resources.Load<CodeCaseAsset>(path)
                    ?? throw new CommandException("케이스를 찾을 수 없습니다. " + path))).Select(asset => asset.Read()).ToArray();

        public KernelRuntime CreateRuntime()
        {
            KernelRuntime runtime = ClinicScenario.Create();
            runtime.CampaignId = campaignId ?? "";
            worldData?.ConfigureClock(runtime);
            runtime.Language = commandLanguage;
            runtime.DisplayLanguage = string.IsNullOrWhiteSpace(displayLanguage) ? worldData != null ? worldData.displayLanguage : "ko" : displayLanguage;
            ContentTextTableAsset.Install(runtime, textTables.Concat(worldData != null ? worldData.textTables : Array.Empty<ContentTextTableAsset>())
                .Concat(terminalConversations.Where(c => c != null).SelectMany(c => c.textTables)).Distinct().ToArray());
            if (consultation.Length > 0) { runtime.Consultation.Clear(); runtime.Consultation.AddRange(consultation); }
            profiles?.Validate();
            EntityInstanceAsset[] profileInstances = profiles != null ? profiles.All.Select(p => p.entity).Where(p => p != null).ToArray() : Array.Empty<EntityInstanceAsset>();
            EntityAssetCompiler.Install(runtime, schemas.Concat(worldData != null ? worldData.schemas : Array.Empty<EntitySchemaAsset>()).Distinct().ToArray(),
                instances.Concat(profileInstances).Concat(worldData != null ? worldData.Roots : Array.Empty<EntityInstanceAsset>()).Distinct().ToArray(), additionalObjects);
            profiles?.ApplyDescriptions(runtime);
            runtime.StoryStartFact = storyStartFact;
            runtime.ApplyStoryEffects(initialStoryState);
            runtime.RefreshInitialKnowledge();
            worldData?.ApplyInformation(runtime);
            foreach (NewspaperArticleAsset item in newspaper) if (item != null && !item.supplemental) runtime.RegisterNews(item.article);
            runtime.DeliverNewspaper();
            foreach (ConsultationPoolAsset pool in consultationPools ?? Array.Empty<ConsultationPoolAsset>())
                if (pool != null) runtime.RegisterConsultationPool(pool.poolId, pool.episodes);
            void RegisterStory()
            {
                foreach (TerminalConversationAsset item in terminalConversations) if (item != null) runtime.RegisterTerminalConversation(item.conversation);
                foreach (ClinicDayPlanAsset item in clinicDays) if (item != null) runtime.RegisterClinicDay(item.plan);
            }
            var documents = ReadCaseDocuments();
            StoryMail[] deliveries = mail.Where(item => item != null).Select(item => item.message).ToArray();
            if (documents.Length != 0)
                CodeCaseCompiler.Install(runtime, documents, evaluateOutcomes: false, deliveries: deliveries, beforeRules: RegisterStory);
            else RegisterStory();
            foreach (StoryMail message in deliveries)
                if (!documents.Any(doc => doc.EntryMail?.mail.deliveryId == message.id)) runtime.RegisterMail(message);
            foreach (ClinicDayPlanAsset group in storyVisits ?? Array.Empty<ClinicDayPlanAsset>())
                if (group != null) foreach (PatientAppointment visit in group.plan.appointments) runtime.RegisterWalkIn(visit);
            if (profiles != null)
            {
                foreach (var gift in profiles.keepsakes ?? Array.Empty<ClinicProp>())
                    runtime.RegisterKeepsake(gift.id, gift.title);
                foreach (var supply in profiles.supplies ?? Array.Empty<ClinicProp>())
                    runtime.RegisterClinicSupply(supply.id, supply.title);
            }
            runtime.ValidateConsultationItems();
            runtime.InitializeClinicDay(); runtime.InitializeDailyRecord();
            foreach (string id in initialDiscoveries ?? Array.Empty<string>()) runtime.Discover(id, "초기 작전 자료");
            foreach (ObservationDefinition report in initialObservations ?? Array.Empty<ObservationDefinition>()) runtime.Observe(report);
            foreach (WorldScheduleEntry entry in worldEvents ?? Array.Empty<WorldScheduleEntry>()) runtime.RegisterWorldEvent(entry);
            runtime.CheckCaseOutcomes();
            runtime.CaptureScenarioEntityDefaults();
            return runtime;
        }
    }

    [Serializable] public sealed class EntityDefinition
    {
        public string code;
        public string label;
        public DataKind kind = DataKind.Place;
        public string[] aliases = Array.Empty<string>();
        public LocalizedCommandName[] names = Array.Empty<LocalizedCommandName>();
        public string[] requiredFacts = Array.Empty<string>();
        public string[] requiredAuthorities = Array.Empty<string>();
        public string[] forbiddenFacts = Array.Empty<string>();
        public ActionDefinition[] actions = Array.Empty<ActionDefinition>();
        [SerializeReference] public EntityDefinition[] children = Array.Empty<EntityDefinition>();
    }
    [Serializable] public sealed class InputDefinition
    {
        public string name;
        public DataKind kind = DataKind.Any;
        public string typeName = "";
        public EntitySchemaAsset referenceType;
    }
    [Serializable] public sealed class ActionDefinition
    {
        public PlayerAccess playerAccess = PlayerAccess.Inherit;
        public StoryCondition story = new StoryCondition();
        public StoryEffects storyEffects = new StoryEffects();
        public string code;
        public string label;
        public string[] aliases = Array.Empty<string>();
        public LocalizedCommandName[] names = Array.Empty<LocalizedCommandName>();
        public bool property;
        public bool overrides;
        public bool needsReadyThread;
        public InputDefinition[] parameters = Array.Empty<InputDefinition>();
        public float minutes;
        public string[] requiredFacts = Array.Empty<string>();
        public string[] requiredAuthorities = Array.Empty<string>();
        public string[] forbiddenFacts = Array.Empty<string>();
        public DataKind requiredData;
        public string[] unlockFacts = Array.Empty<string>();
        public string[] grantAuthorities = Array.Empty<string>();
        public Datum result = new Datum();
        [Tooltip("Return the target instance's field instead of a constant result.")]
        public string returnField;
        public EntityInstanceAsset returnInstance;
        public FieldWriteDefinition[] fieldWrites = Array.Empty<FieldWriteDefinition>();
        [Tooltip("Change available fields or conversation functions on the target instance after this action.")]
        public MemberToggle[] memberChanges = Array.Empty<MemberToggle>();
        public bool dispatchToThread;
        public ObservationDefinition[] reports = Array.Empty<ObservationDefinition>();
        public string[] discoveries = Array.Empty<string>();
        public string[] incidents = Array.Empty<string>();
        public ActionResponseDefinition[] responses = Array.Empty<ActionResponseDefinition>();
    }
}
