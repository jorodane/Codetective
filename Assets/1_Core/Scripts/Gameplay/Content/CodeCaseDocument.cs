using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public enum CaseNodeKind { Command, Response, Condition, All, Any, Outcome, Mail, Information, MailChoice, Conversation, Dialogue, Report }

    [Serializable]
    public sealed class CodeCaseDocument
    {
        public const int CurrentVersion = 2;
        public static bool SupportsVersion(int value) => value == 1 || value == CurrentVersion;
        public int version = CurrentVersion;
        public string id = "";
        public string title = "";
        public string previewWorldGuid = "";
        public int graphLayoutVersion;
        public List<CaseObject> objects = new List<CaseObject>();
        public List<CaseNode> nodes = new List<CaseNode>();
        public List<CaseLink> links = new List<CaseLink>();
        public StoryEffects initialState = new StoryEffects();
        public ObservationDefinition[] initialObservations = Array.Empty<ObservationDefinition>();
        public CaseReportForm report = new CaseReportForm();
        public TextTranslation[] translations = Array.Empty<TextTranslation>();
        public CaseNode EntryMail => nodes.FirstOrDefault(node => node?.kind == CaseNodeKind.Mail);
        public bool UsesActionFlow => version >= 2;
        public bool HasReport => nodes.Any(node => node?.kind == CaseNodeKind.Report) || report?.Enabled == true;
    }

    [Serializable]
    public sealed class CaseReportForm
    {
        // Empty uses the entry mail (and its acceptance choices, if any).
        public string startNodeId = "";
        public CaseReportPage[] pages = Array.Empty<CaseReportPage>();
        public StoryEffects onComplete = new StoryEffects();
        public bool Enabled => pages != null && pages.Length > 0;
    }

    [Serializable]
    public sealed class CaseObject
    {
        public bool shared;
        public string id = "";
        public string schema = "Person";
        public string label = "", labelKey = "";
        public bool knownAtStart;
        public bool photoMirrored;
        public int diskKB, scratchKB, programDisk;
        public EvidenceLayout inspection;
        public FieldLayout map;
        public FieldPlacement placement;
        public RecordingSegment[] recording = Array.Empty<RecordingSegment>();
        public LocalizedCommandName[] names = Array.Empty<LocalizedCommandName>();
        public CaseField[] fields = Array.Empty<CaseField>();
    }

    [Serializable]
    public sealed class CaseField
    {
        public string code = "";
        public Datum value = Datum.Empty;
    }

    [Serializable]
    public sealed class CaseVisitRules
    {
        public string profileId, patientName, title, description;
        public int startMinute, endMinute;
        public StoryCondition condition;
        public StoryEffects onArrival, onCompleted, onTimeLimit;
        public bool securityIntervention;
        public GuestWish[] wishes = Array.Empty<GuestWish>();
        public string coffeeReply = "", declineReply = "";
        public string secondCupReply = "", repeatDeclineReply = "";
    }

    [Serializable]
    public sealed class CaseNode
    {
        public string id = "", title = "", titleKey = "";
        // Authoring bookmark only. Wires determine what a player may see.
        public string phase = "";
        public CaseNodeKind kind;
        public float x, y;
        public float editorWidth, editorHeight;
        // The entry card has an independent position inside its conversation.
        public float entryOffsetX, entryOffsetY;
        public int priority;
        // Report nodes own one checkpoint page. Order is independent from
        // their position and the investigation dependency wires.
        public int reportOrder;
        public CaseReportPage reportPage;
        public CaseCommand command = new CaseCommand();
        public CaseResponse response = new CaseResponse();
        public CaseCheck condition = new CaseCheck();
        public StoryEffects outcome = new StoryEffects();
        public CaseMail mail = new CaseMail();
        public string informationId = "";
        public string[] informationFields = Array.Empty<string>();
        public string contactId = "";
        // Dialogue, information and command branches may all belong to a
        // conversation block. Dialogue node IDs also identify saved checkpoints.
        public string conversationId = "";
        // An empty legacy owner can be inferred from incoming wires. An explicit
        // parent-graph node must remain outside, even with an internal prerequisite.
        public bool keepInParentGraph;
        // A root-completion command explicitly exported from inside the block
        // also has a visible exit there. Ordinary outer completion links don't.
        public string parentExitFrom = "";
        public CaseConversationSettings conversationSettings = new CaseConversationSettings();
        public TerminalConversationStep dialogueStep;
        // Standalone consultation drafts share the graph/card routing tools,
        // but retain their own authored response captions and clue fields.
        public bool consultationNode;
        public string consultationKey = "", consultationPoolId = "";
        public string consultationGreeting = "", consultationFarewell = "";
        public CaseVisitRules visitRules;
        public double consultationArrivalDelaySeconds;
        public ConsultationLine consultationLine = new ConsultationLine();
        // Legacy single-line case files are upgraded without changing their IDs.
        public TerminalDialogueLine dialogue = new TerminalDialogueLine();

        // A second spelling has no graph identity of its own. Keep the original node ID
        // for prerequisites, response selection, report flags and saved progress.
        internal IEnumerable<CaseNode> CommandDirections()
        {
            yield return this;
            if (command?.unordered != true || command.argumentIds?.Length != 1) yield break;
            var reverse = (CaseNode)MemberwiseClone();
            reverse.command = command.Reversed();
            yield return reverse;
        }

        public string DisplayName => kind == CaseNodeKind.Report && reportPage != null ?
            (!string.IsNullOrWhiteSpace(reportPage.title) ? reportPage.title : !string.IsNullOrWhiteSpace(reportPage.titleKey) ? reportPage.titleKey : "답안 제출") :
            !string.IsNullOrWhiteSpace(title) ? title : string.IsNullOrWhiteSpace(titleKey) ? id : titleKey;
    }

    [Serializable]
    public sealed class CaseConversationSettings
    {
        public string introductionTitle = "", introductionSubtitle = "";
        public int version = 1;
        public TerminalDisconnectPolicy disconnectPolicy;
        public TerminalResumePolicy resumePolicy;
        public double redialSeconds;
        public bool pauseWorld = true;
        public bool stayConnected;
        public bool keepEndScreen;
        public bool advanceWithEnter = true;
        public StoryEffects onComplete = new StoryEffects();
        public StoryEffects onCancel = new StoryEffects();

        public static CaseConversationSettings From(TerminalConversationDefinition definition) => new CaseConversationSettings
        {
            introductionTitle = definition.introductionTitle, introductionSubtitle = definition.introductionSubtitle,
            disconnectPolicy = definition.disconnectPolicy, resumePolicy = definition.resumePolicy, redialSeconds = definition.redialSeconds,
            pauseWorld = definition.pauseWorld, stayConnected = definition.stayConnected, keepEndScreen = definition.keepEndScreen, advanceWithEnter = definition.advanceWithEnter,
            onComplete = definition.onComplete?.Copy() ?? new StoryEffects(), onCancel = definition.onCancel?.Copy() ?? new StoryEffects()
        };

        public void Apply(TerminalConversationDefinition definition)
        {
            definition.introductionTitle = introductionTitle; definition.introductionSubtitle = introductionSubtitle;
            definition.disconnectPolicy = disconnectPolicy; definition.resumePolicy = resumePolicy; definition.redialSeconds = redialSeconds;
            definition.pauseWorld = pauseWorld; definition.stayConnected = stayConnected; definition.keepEndScreen = keepEndScreen; definition.advanceWithEnter = advanceWithEnter;
            definition.onComplete = onComplete?.Copy() ?? new StoryEffects();
            definition.onCancel = onCancel?.Copy() ?? new StoryEffects();
        }
    }

    [Serializable]
    public sealed class CaseCommand
    {
        public string targetId = "", code = "";
        public string templateKey = "", toolPartId = "";
        public bool unordered;
        internal CaseCommand Reversed()
        {
            var copy = (CaseCommand)MemberwiseClone();
            copy.targetId = argumentIds[0];
            copy.argumentIds = new[] { targetId };
            return copy;
        }
        public string[] argumentIds = Array.Empty<string>();
        public LocalizedCommandName[] names = Array.Empty<LocalizedCommandName>();
        public OperationInput[] parameters = Array.Empty<OperationInput>();
        public bool overrides;
        public bool dispatchToThread;
        public float minutes = 1;
        public float workMinutes;
        public int workRamKB;
        public string programStep = "";
    }

    [Serializable]
    public sealed class CaseMail
    {
        public string deliveryId = "";
        public int chapter;
        public string profileId = "";
        // A return notice carries a new final form for the same investigation.
        public string returnedCaseId = "";
        public bool showInIndex;
        public bool closeCommandsOnCompletion;
        public StoryCondition condition = new StoryCondition();
        public string sender = "현장지원과", subject = "신고 접수", body = "";
        public int day = 1;
    }

    [Serializable]
    public sealed class CaseResponse
    {
        public Datum result = Datum.Text("");
        public string productId = "";
        public PhotoRegion photoRegion;
        public string partId = "";
        public string[] argumentIds = Array.Empty<string>();
        public string[] discoveries = Array.Empty<string>();
        public ObservationDefinition[] reports = Array.Empty<ObservationDefinition>();
        public OperationFieldWrite[] writes = Array.Empty<OperationFieldWrite>();
        public MemberToggle[] memberChanges = Array.Empty<MemberToggle>();
        public StoryEffects onExecute = new StoryEffects();
        public StoryEffects onReport = new StoryEffects();
    }

    [Serializable]
    public sealed class CaseLink
    {
        public string from = "", to = "";
        // Answer routes are projected from the step's answers, not duplicated
        // in the document's ordinary wire list.
        [NonSerialized] public string answerKey = "";
    }
}
