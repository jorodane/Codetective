using System;
using System.Collections.Generic;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public enum CaseNodeKind { Command, Response, Condition, All, Any, Outcome }

    [Serializable]
    public sealed class CodeCaseDocument
    {
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        public string id = "";
        public string title = "";
        public List<CaseObject> objects = new List<CaseObject>();
        public List<CaseNode> nodes = new List<CaseNode>();
        public List<CaseLink> links = new List<CaseLink>();
        public StoryEffects initialState = new StoryEffects();
        public ObservationDefinition[] initialObservations = Array.Empty<ObservationDefinition>();
        public TextTranslation[] translations = Array.Empty<TextTranslation>();
    }

    [Serializable]
    public sealed class CaseObject
    {
        public string id = "";
        public string schema = "Person";
        public string label = "", labelKey = "";
        public bool knownAtStart;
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
    public sealed class CaseNode
    {
        public string id = "", title = "";
        public CaseNodeKind kind;
        public float x, y;
        public int priority;
        public CaseCommand command = new CaseCommand();
        public CaseResponse response = new CaseResponse();
        public CaseCheck condition = new CaseCheck();
        public StoryEffects outcome = new StoryEffects();

        public string DisplayName => string.IsNullOrWhiteSpace(title) ? id : title;
    }

    [Serializable]
    public sealed class CaseCommand
    {
        public string targetId = "", code = "";
        public LocalizedCommandName[] names = Array.Empty<LocalizedCommandName>();
        public OperationInput[] parameters = Array.Empty<OperationInput>();
        public bool overrides;
        public bool dispatchToThread;
        public float minutes = 1;
    }

    [Serializable]
    public sealed class CaseResponse
    {
        public Datum result = Datum.Text("");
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
    }
}
