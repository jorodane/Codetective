using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum DataKind { Empty, Any, Number, Text, Person, Item, Statement, Photo, Document, Log, Place, Time, Analysis, Rule, Relationship, Clue, Protocol, Thread, Task, Entity, Boolean, Array, Dictionary, Keyword, Event, Organization }
    public enum AgentState { Ready, Executing, Waiting, Disconnected }

    [Serializable]
    public sealed class Datum
    {
        public DataKind kind;
        public string id = "";
        public string label = "";
        public string text = "";
        public string labelKey = "", textKey = "";
        public double number;
        public string schemaId = "";
        public CollectionValue collection;
        // Only a trusted authored action may mark its returned text as narrative.
        public bool authoredNarrative;
        // Only the assignment that dispatches a recipe should await its item.
        [NonSerialized] internal bool dispatchesCombination, startsAnalysis;
        public static Datum List(params Datum[] items) => CollectionValue.Create(DataKind.Array, items);
        public static Datum Dict(params Datum[] keysAndValues) => CollectionValue.Create(DataKind.Dictionary, keysAndValues);
        public Datum[] Elements
        {
            get
            {
                if (collection == null || collection.nodes == null || collection.nodes.Length == 0 || collection.nodes[0].kind != kind)
                    throw new CommandException("자료 모음의 루트가 유효하지 않습니다.");
                return collection.Elements();
            }
        }
        public bool CanReferenceEntity => kind != DataKind.Empty && kind != DataKind.Number && kind != DataKind.Text &&
            kind != DataKind.Boolean && kind != DataKind.Protocol && kind != DataKind.Task && kind != DataKind.Array && kind != DataKind.Dictionary;
        public static Datum Empty => new Datum();
        public static Datum Ref(DataKind kind, string id, string label, string text = "") =>
            new Datum { kind = kind, id = id, label = label, text = text };
        public static Datum Text(string text) => Text(text, "");
        public static Datum Text(string text, string key) => new Datum { kind = DataKind.Text, text = text, label = text, textKey = key };
        public static Datum Number(double value) => new Datum { kind = DataKind.Number, number = value, label = value.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        public static Datum Boolean(bool value) => new Datum { kind = DataKind.Boolean, number = value ? 1 : 0, label = value ? "true" : "false" };
        public Datum Copy() { var copy = (Datum)MemberwiseClone(); copy.collection = kind == DataKind.Array || kind == DataKind.Dictionary ? collection?.Copy() : null; return copy; }
        public override string ToString() => kind == DataKind.Empty ? "비어 있음" :
            kind == DataKind.Array ? "[" + string.Join(", ", Elements.Select(e => e.ToString())) + "]" :
            kind == DataKind.Dictionary ? "{" + string.Join(", ", Elements.Select(e => e.ToString())) + "}" :
            string.IsNullOrEmpty(text) || text == label ? label : label + " — " + text;
    }

    [Serializable]
    public sealed class DataSlot
    {
        public int id;
        public string name;
        public string declaredType = "";
        public bool pendingCombination;
        public bool initialReference, localFile;
        public int folderId;
        public Datum value = Datum.Empty;
    }

    public sealed class Parameter
    {
        public string Name { get; }
        public DataKind Kind { get; }
        public string SchemaId { get; }
        public Parameter(string name, DataKind kind, string schemaId = "") { Name = name; Kind = kind; SchemaId = schemaId ?? ""; }
        public string TypeName(CommandLocale language) => string.IsNullOrEmpty(SchemaId) ? CommandVocabulary.KindName(Kind, language) : SchemaId;
    }

    [Serializable]
    public sealed class AccessRule
    {
        public PlayerAccess PlayerAccess = PlayerAccess.Inherit;
        public StoryCondition Story = new StoryCondition();
        public string[] Facts = Array.Empty<string>();
        public string[] Authorities = Array.Empty<string>();
        public string[] ForbiddenFacts = Array.Empty<string>();
        public DataKind RequiredData = DataKind.Empty;
        public bool NeedsReadyThread;
        [NonSerialized] public Func<KernelRuntime, bool> Condition;
        [NonSerialized] public Func<KernelRuntime, Entity, bool> TargetCondition;
        public AccessRule Copy() => new AccessRule { Facts = Facts.ToArray(), Authorities = Authorities.ToArray(), ForbiddenFacts = ForbiddenFacts.ToArray(),
            RequiredData = RequiredData, NeedsReadyThread = NeedsReadyThread, Condition = Condition, TargetCondition = TargetCondition, PlayerAccess = PlayerAccess, Story = Story?.Copy() ?? new StoryCondition() };

        public string Denial(KernelRuntime runtime, IEnumerable<Datum> locals = null, Entity target = null, bool ignorePlayerAccess = false)
        {
            if (!ignorePlayerAccess && PlayerAccess == PlayerAccess.Internal) return "현재 제공되지 않는 항목입니다.";
            if (Story != null && !Story.Matches(runtime)) return "현재 이야기 진행 상태에서는 사용할 수 없습니다.";
            if (Facts.Any(f => !runtime.KnowsFlag(f))) return "아직 필요한 정보를 알지 못합니다.";
            if (Authorities.Any(a => !runtime.HasAuthority(a))) return "작전 권한이 없습니다.";
            if (ForbiddenFacts.Any(runtime.KnowsFlag)) return "현재 금지된 권한입니다.";
            if (RequiredData != DataKind.Empty && !runtime.Data.Values.Any(v => v.value.kind == RequiredData) &&
                !(locals ?? Array.Empty<Datum>()).Any(v => v.kind == RequiredData))
                return "필요한 데이터를 보유하고 있지 않습니다.";
            if (NeedsReadyThread && !runtime.Threads.Any(t => t.State == AgentState.Ready)) return "활동 가능한 Thread가 없습니다.";
            if (Condition != null && !Condition(runtime)) return "현재 상태에서는 수행할 수 없습니다.";
            if (TargetCondition != null && (target == null || !TargetCondition(runtime, target))) return "현재 대상 상태에서는 수행할 수 없습니다.";
            return null;
        }
    }

    internal enum ContactAction { None, Call, Reply }

    public sealed class Operation
    {
        public string Code;
        public string Label;
        public string[] Aliases = Array.Empty<string>();
        public LocalizedCommandName[] Names = Array.Empty<LocalizedCommandName>();
        public Parameter[] Parameters = Array.Empty<Parameter>();
        public DataKind ReturnKind;
        public string ReturnSchemaId = "";
        public bool Overrides;
        public bool Property;
        public bool Variadic;
        public double Minutes;
        public AccessRule Access = new AccessRule();
        public Func<Invocation, Datum> Invoke;
        public bool DispatchToThread;
        internal ContactAction Contact;
        internal bool ReadOnly;
        public bool IsProgramRun => Code == "run" && (Parameters.Length == 1 || Parameters.Length == 2) &&
            Parameters.All(p => p.SchemaId == "DigitalFile");
        internal bool IsExamination => Code == "examine" && !Property && !Variadic && Parameters.Length == 0;
        internal Func<Invocation, string> RepeatContent;
        internal Func<Invocation, (Operation Operation, Invocation Call)> RepeatRedirect;
        internal string StableHistoryId;
        internal ActionResponseDefinition[] CaseBindings;
        internal Func<KernelRuntime, string[], IEnumerable<string>> ArgumentCandidates;
        internal string HistoryKey => string.IsNullOrEmpty(StableHistoryId) ? Key : "case:" + StableHistoryId;
        public string Key => Code + (Property ? ":property" : "(" + string.Join(",", Parameters.Select(p => p.Kind + ":" + p.SchemaId)) + (Variadic ? ",..." : "") + ")");
        public string Signature => Property ? Code : Code + "(" +
            string.Join(", ", Parameters.Select(p => p.TypeName(CommandLocale.English) + " " + p.Name)) + (Variadic ? ", ..." : "") + ")";
        public string NameFor(CommandLocale language) => CommandVocabulary.Name(Code, Names, language);
        public string LabelFor(CommandLocale language) => CommandVocabulary.Description(Label, Names, language);
        public string SignatureFor(CommandLocale language, string name = null) => Property ? name ?? NameFor(language) : (name ?? NameFor(language)) + "(" +
            string.Join(", ", Parameters.Select(p => p.SchemaId == "DigitalFile" ? CommandVocabulary.ParameterName(p.Name, language) :
                CommandVocabulary.KindName(p.Kind, language) + " " + CommandVocabulary.ParameterName(p.Name, language))) + (Variadic ? ", ..." : "") + ")";
        public IEnumerable<string> AllNames => CommandVocabulary.Names(Code, Aliases, Names);
        public bool Matches(string name) => AllNames.Contains(name);
    }

    public sealed partial class Entity
    {
        public string Id;
        public bool CaseActionsOnly;
        public bool PhotoMirrored;
        public string Label;
        public string LabelKey = "";
        public DataKind Kind;
        public string[] Aliases = Array.Empty<string>();
        public LocalizedCommandName[] Names = Array.Empty<LocalizedCommandName>();
        public AccessRule Access = new AccessRule();
        public readonly Dictionary<string, Entity> Children = new Dictionary<string, Entity>(StringComparer.Ordinal);
        // Legacy C# hooks, configured when constructing a world. Mutable, persistent functions use AddFunction.
        public readonly List<Operation> Operations = new List<Operation>();
        public Entity(string id, string label, DataKind kind) { Id = id; Label = label; Kind = kind; }
        public string NameFor(CommandLocale language) => CommandVocabulary.Name(Id, Names, language);
        public string LabelFor(CommandLocale language) => CommandVocabulary.Description(Label, Names, language);
        public IEnumerable<string> AllNames => CommandVocabulary.Names(Id, Aliases, Names);
        public Entity Child(string name) => Children.TryGetValue(name, out Entity child) ? child :
            Children.Values.FirstOrDefault(e => e.AllNames.Contains(name));
        public Operation Find(string name) => EffectiveOperations.FirstOrDefault(o => o.Matches(name));
    }

    public sealed class Invocation
    {
        public KernelRuntime Runtime;
        public Entity Target;
        public Datum[] Arguments;
        public string AgentId;
        internal string InspectionVariant;
        internal Func<string> CompletedContent;
    }

    public sealed class Completion
    {
        public string Label;
        public string Replacement;
        public DisplayedObjectReference? DisplayedReference { get; }
        public bool PreviouslyCompleted => ExecutionRecord?.completed == true;
        internal CommandExecutionRecord ExecutionRecord { get; set; }
        public Completion(string label, string replacement, DisplayedObjectReference? displayedReference = null)
        { Label = label; Replacement = replacement; DisplayedReference = displayedReference; }
    }

    public sealed class ExecutionResult
    {
        public bool Success;
        public string Message;
        public Datum Value;
        public ObjectReferenceText LinkedContent;
        public static ExecutionResult Ok(string message, Datum value = null) => new ExecutionResult { Success = true, Message = message, Value = value ?? Datum.Empty };
        public static ExecutionResult Error(string message) => new ExecutionResult { Message = message, Value = Datum.Empty };
    }

    public sealed class CommandException : Exception
    {
        public CommandException(string message) : base(message) { }
    }

    public enum ConsultationEmotion { Neutral, Warm, Worried, Pensive, Curious, Firm }

    [Serializable]
    public sealed class ConsultationLine
    {
        // Empty entry IDs in the containing appointment/episode retain the
        // original sequential dialogue. Graph-authored lines have stable IDs.
        public string id = "", nextLineId = "";
        public string profileId = "client";
        public string speaker = "상담 손님";
        public string sentence;
        // Presentation-only. The graph, authored episodes and saved route keep a
        // stable motion ID, not a reference to a particular visitor prefab.
        public string motionId = "";
        // Optional seated gesture for the opening phrase. Room clips use motionId.
        public string gestureId = "";
        public ConsultationEmotion emotion;
        public string keyword;
        public string fact;
        public string dataName;
        public DataKind kind = DataKind.Clue;
        public string[] responses = Array.Empty<string>();
        public ConsultationResponseRoute[] responseRoutes = Array.Empty<ConsultationResponseRoute>();
        public ConsultationReaction[] reactions = Array.Empty<ConsultationReaction>();
        public int ResponseCount => responses?.Length ?? 0;
        public ConsultationLine Copy()
        {
            var copy = (ConsultationLine)MemberwiseClone();
            copy.responses = responses?.ToArray() ?? Array.Empty<string>();
            copy.reactions = (reactions ?? Array.Empty<ConsultationReaction>()).Select(r => r?.Copy()).ToArray();
            copy.responseRoutes = (responseRoutes ?? Array.Empty<ConsultationResponseRoute>())
                .Select(route => route?.Copy() ?? new ConsultationResponseRoute()).ToArray();
            return copy;
        }
    }

    [Serializable]
    public sealed class KernelSnapshot
    {
        public string campaignId;
        public string activeTerminalConversation;
        public TerminalConversationProgress[] terminalConversations;
        public TerminalConsoleSnapshot terminalConsole;
        public VoiceAlias[] voiceAliases;
        public int contentTextVersion;
        public int version = 1;
        public int day;
        public double minute;
        public GameDateTime calendarStart;
        public string[] knowledgeOnlyIds;
        public string[] occurredEventIds;
        public double suspicion;
        public double exposure;
        public double responseMinutes;
        public int consultationIndex;
        public bool dayEnded;
        public bool coffeeReceived;
        public string[] facts;
        public string[] authorities;
        public DataSlot[] data;
        public int nextDataId;
        public FieldPlacement[] fieldObjects;
        public FieldObservation[] fieldMemory;
        public FieldSoundSample[] fieldSounds;
        public LibraryFolder[] libraryFolders;
        public FloppyDisk[] floppies;
        public string mountedA, mountedB;
        public DataSlot floppyTransfer;
        public AnalysisJob analysis;
        public string lastProgramReport;
        public int nextLibraryFolderId;
        public EvidenceRecord[] evidence;
        public int nextEvidenceNumber;
        public string[] protocols;
        public string[] recordedClues;
        public AgentSnapshot[] agents;
        public EntitySnapshot[] entities;
        public DiscoveryRecord[] discoveries;
        public ObservationRecord[] observations;
        public WorldEventRecord[] worldEvents;
        public string[] completedWorldEvents;
        public ConsultationNote[] consultationNotes;
        public int nextConsultationNoteId;
        public MailProgress[] mailProgress;
        public CaseReportProgress[] caseReports;
        public DrawerState[] drawers;
        public StoredItemState[] storedItems;
        public TriggerValue[] triggers;
        public QuestProgress[] quests;
        public NewspaperEdition[] newspapers;
        public ClinicDayState clinicDay;
        public int consultationSeed;
        public int[] heardConsultationLines;
        public DayPresentationState dayPresentation;
        public DailyLedger dayLedger;
        public DailyRecord[] dailyRecords;
        public ConfirmedReservation[] confirmedReservations;
        public CommandExecutionRecord[] commandExecutions;
    }

    [Serializable]
    public sealed class EntitySnapshot
    {
        public DataViewerDefinition viewer;
        public bool hasViewerOverride;
        public string id;
        public string label;
        public string labelKey;
        public string schemaId;
        public string[] rootNames;
        public string[] aliases;
        public LocalizedCommandName[] names;
        public DataSlot[] values;
        public EntityChildSnapshot[] children;
        public VariableDefinition[] localVariables;
        public OperationDefinition[] localFunctions;
        public string[] disabledVariables;
        public string[] disabledFunctions;
        public PlayerAccessOverride[] playerAccess;
    }
    [Serializable] public sealed class EntityChildSnapshot { public string name; public string id; }

    [Serializable]
    public sealed class AgentSnapshot
    {
        public string id;
        public AgentState state;
        public string message;
        public string location;
        public string placeId, destinationId;
        public Datum report;
        public double delay;
        public string sceneAction, transferItemId;
        public string replyConversationId;
        public DataSlot[] cipherTable;
        public string[] knowledgeFlags, grantedAuthorities;
        public ObservationRecord[] observations;
        public string[] discoveries;
        public DiscoveryRecord[] identityHints;
        public FrameSnapshot[] frames;
        public CommandExecutionRecord[] commandExecutions;
        public StoryEffects[] reportEffects;
    }

    [Serializable]
    public sealed class FrameSnapshot
    {
        public string source;
        public int cursor;
        public string returnTarget;
        public DataSlot[] locals;
    }
}
