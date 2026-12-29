using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Codetective.Operations
{
    public enum TerminalConversationPhase { Dormant, Speaking, AwaitingCommand, Completed, Introducing, Cancelled, OnCall }
    public enum TerminalGoalKind { None, Help, Allocate, BindReference, Invoke, Free, StoryCondition }
    public enum TerminalEmotion { Normal, Angry }
    [Serializable] public sealed class TerminalDialogueLine
    {
        public string text = "", textKey = "";
        public string speaker = "", speakerKey = "";
        public double charactersPerSecond = 32, pauseAfter = 0.7, effectSeconds = 0.55;
        public TerminalEmotion emotion;
        public TerminalDialogueLine Copy() => (TerminalDialogueLine)MemberwiseClone();
    }
    [Serializable] public sealed class TerminalCommandGoal
    {
        public TerminalGoalKind kind;
        public string dataName = "{slot}", targetId = "", operation = "";
        public int argumentCount;
        public bool preferVariable = true, acceptExisting = true;
        public StoryCondition condition = new StoryCondition();
        public TerminalCommandGoal Copy() => new TerminalCommandGoal { kind = kind, dataName = dataName, targetId = targetId, operation = operation,
            argumentCount = argumentCount, preferVariable = preferVariable, acceptExisting = acceptExisting, condition = condition?.Copy() ?? new StoryCondition() };
    }
    [Serializable] public sealed class TerminalConversationStep
    {
        public string id;
        public string nextStepId = "";
        public bool endConversation;
        public string[] previousIds = Array.Empty<string>();
        public TerminalDialogueLine[] lines = Array.Empty<TerminalDialogueLine>();
        public TerminalCommandGoal goal = new TerminalCommandGoal();
        public TerminalAnswer[] answers = Array.Empty<TerminalAnswer>();
        public string[] discoveries = Array.Empty<string>();
        public ObservationDefinition[] reports = Array.Empty<ObservationDefinition>();
        public StoryEffects onComplete = new StoryEffects();
        public TerminalConversationStep Copy() => new TerminalConversationStep
        {
            id = id, nextStepId = nextStepId, endConversation = endConversation,
            previousIds = previousIds?.ToArray() ?? Array.Empty<string>(),
            lines = lines.Select(line => line.Copy()).ToArray(),
            goal = goal.Copy(),
            answers = answers?.Select(answer => answer.Copy()).ToArray() ?? Array.Empty<TerminalAnswer>(),
            discoveries = discoveries?.ToArray() ?? Array.Empty<string>(),
            reports = reports?.Select(report => report.Copy()).ToArray() ?? Array.Empty<ObservationDefinition>(),
            onComplete = onComplete.Copy()
        };
    }
    [Serializable] public sealed class TerminalAnswer
    {
        public string key;
        // Empty inherits the step's normal route. An explicit end overrides it.
        public string nextStepId = "";
        public bool endConversation;
        public TerminalDialogueLine[] reply = Array.Empty<TerminalDialogueLine>();
        public StoryEffects effects = new StoryEffects();
        public TerminalAnswer Copy() => new TerminalAnswer
        {
            key = key, nextStepId = nextStepId, endConversation = endConversation,
            reply = reply?.Select(line => line.Copy()).ToArray() ?? Array.Empty<TerminalDialogueLine>(),
            effects = effects?.Copy() ?? new StoryEffects()
        };
    }
    [Serializable] public sealed class TerminalConversationDefinition
    {
        public string id = "", requiredMailRead = "", pageId = "kernel", variableBase = "practice", speaker = "운영자", speakerKey = "";
        public string requiredMailAccepted = "", requiredMailChoice = "";
        public string introductionTitle = "", introductionSubtitle = "";
        public string koreanVariableBase = "";
        public string contactId = "", legacyReadMailToSkip = "";
        public TerminalConnectionMode connectionMode;
        public TerminalDisconnectPolicy disconnectPolicy;
        public TerminalResumePolicy resumePolicy;
        public double redialSeconds;
        // Empty preserves the sequential order of older conversation assets.
        public string entryStepId = "";
        public int firstDay = 1, lastDay = int.MaxValue;
        public bool pauseWorld = true;
        public bool stayConnected;
        public bool keepEndScreen;
        public bool replacesStartupGuide;
        public bool unlockCommandsByStep;
        public bool advanceWithEnter;
        public bool useSpeakerPrompt;
        public bool skipIfMailAlreadyReadOnExistingSave;
        public StoryCondition condition = new StoryCondition();
        public TerminalConversationStep[] steps = Array.Empty<TerminalConversationStep>();
        public TerminalDialogueLine[] forgivingReplies = Array.Empty<TerminalDialogueLine>(), angryReplies = Array.Empty<TerminalDialogueLine>();
        public int angryAfter = 3;
        public string[] completionDiscoveries = Array.Empty<string>();
        public ObservationDefinition[] completionReports = Array.Empty<ObservationDefinition>();
        public StoryEffects onComplete = new StoryEffects();
        public StoryEffects onCancel = new StoryEffects();

        public bool HasExplicitRoutes => !string.IsNullOrEmpty(entryStepId) || steps.Any(step => step.endConversation ||
            !string.IsNullOrEmpty(step.nextStepId) || (step.answers ?? Array.Empty<TerminalAnswer>()).Any(answer =>
                answer.endConversation || !string.IsNullOrEmpty(answer.nextStepId)));

        public TerminalConversationStep EntryStep => string.IsNullOrEmpty(entryStepId) ? steps.FirstOrDefault() :
            steps.FirstOrDefault(step => step.id == entryStepId);

        public TerminalConversationStep NextStep(TerminalConversationStep step, string answerKey = "")
        {
            if (step == null) return null;
            TerminalAnswer answer = (step.answers ?? Array.Empty<TerminalAnswer>()).FirstOrDefault(item => item.key == answerKey);
            if (answer?.endConversation == true) return null;
            if (!string.IsNullOrEmpty(answer?.nextStepId)) return steps.FirstOrDefault(item => item.id == answer.nextStepId);
            if (step.endConversation) return null;
            if (!string.IsNullOrEmpty(step.nextStepId)) return steps.FirstOrDefault(item => item.id == step.nextStepId);
            int index = Array.IndexOf(steps, step) + 1;
            return string.IsNullOrEmpty(entryStepId) && index > 0 && index < steps.Length ? steps[index] : null;
        }

        public TerminalConversationDefinition Copy() => new TerminalConversationDefinition { id = id, requiredMailRead = requiredMailRead, pageId = pageId,
            requiredMailAccepted = requiredMailAccepted, requiredMailChoice = requiredMailChoice,
            introductionTitle = introductionTitle, introductionSubtitle = introductionSubtitle, useSpeakerPrompt = useSpeakerPrompt,
            contactId = contactId, legacyReadMailToSkip = legacyReadMailToSkip, connectionMode = connectionMode,
            disconnectPolicy = disconnectPolicy, resumePolicy = resumePolicy, redialSeconds = redialSeconds, entryStepId = entryStepId,
            variableBase = variableBase, koreanVariableBase = koreanVariableBase, speaker = speaker, speakerKey = speakerKey, firstDay = firstDay, lastDay = lastDay, pauseWorld = pauseWorld, stayConnected = stayConnected, keepEndScreen = keepEndScreen, replacesStartupGuide = replacesStartupGuide,
            unlockCommandsByStep = unlockCommandsByStep, advanceWithEnter = advanceWithEnter, skipIfMailAlreadyReadOnExistingSave = skipIfMailAlreadyReadOnExistingSave,
            condition = condition.Copy(), steps = steps.Select(s => s.Copy()).ToArray(), forgivingReplies = forgivingReplies.Select(l => l.Copy()).ToArray(),
            angryReplies = angryReplies.Select(l => l.Copy()).ToArray(), angryAfter = angryAfter,
            completionDiscoveries = (completionDiscoveries ?? Array.Empty<string>()).ToArray(),
            completionReports = (completionReports ?? Array.Empty<ObservationDefinition>()).Select(report => report.Copy()).ToArray(),
            onComplete = onComplete.Copy(), onCancel = onCancel?.Copy() ?? new StoryEffects() };
        public void Validate()
        {
            if (stayConnected && string.IsNullOrWhiteSpace(contactId))
                throw new CommandException("대사 후에도 통화를 유지할 인물을 선택하세요.");
            if (!string.IsNullOrEmpty(koreanVariableBase) && !CommandParser.IsIdentifier(koreanVariableBase))
                throw new CommandException("한국어 연습용 암호 이름이 유효하지 않습니다.");
            if (!string.IsNullOrEmpty(requiredMailChoice) && (string.IsNullOrEmpty(requiredMailRead) || !CommandParser.IsIdentifier(requiredMailChoice)))
                throw new CommandException("터미널 대화에 필요한 메일 선택지를 확인하세요.");
            if (!Enum.IsDefined(typeof(TerminalConnectionMode), connectionMode) || !Enum.IsDefined(typeof(TerminalDisconnectPolicy), disconnectPolicy) ||
                !Enum.IsDefined(typeof(TerminalResumePolicy), resumePolicy) || redialSeconds < 0 || !Finite(redialSeconds))
                throw new CommandException("터미널 연결 방식이나 재연결 대기 시간이 유효하지 않습니다.");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(pageId) || !CommandParser.IsIdentifier(variableBase) || firstDay < 1 || lastDay < firstDay || angryAfter < 1 ||
                steps == null || steps.Length == 0 || steps.Length > 64 || steps.Any(s => s == null || string.IsNullOrWhiteSpace(s.id) || s.goal == null || s.lines == null) || steps.Select(s => s.id).Distinct().Count() != steps.Length ||
                forgivingReplies == null || angryReplies == null || condition == null || onComplete == null) throw new CommandException("터미널 대화의 ID, 단계 또는 시작 조건이 유효하지 않습니다.");
            int lineCount = steps.Sum(step => step.lines.Length) + forgivingReplies.Length + angryReplies.Length;
            ValidateLines(steps.SelectMany(step => step.lines).Concat(forgivingReplies).Concat(angryReplies));
            foreach (TerminalConversationStep step in steps)
            {
                TerminalCommandGoal goal = step.goal;
                if (!Enum.IsDefined(typeof(TerminalGoalKind), goal.kind) || goal.argumentCount < -1 || goal.condition == null || step.onComplete == null ||
                    (goal.kind == TerminalGoalKind.Invoke && (string.IsNullOrWhiteSpace(goal.targetId) || !CommandParser.IsIdentifier(goal.operation))) ||
                    (goal.kind == TerminalGoalKind.BindReference && string.IsNullOrWhiteSpace(goal.targetId)) ||
                    (goal.kind == TerminalGoalKind.Allocate || goal.kind == TerminalGoalKind.Free || goal.kind == TerminalGoalKind.BindReference) && !CommandParser.IsIdentifier((goal.dataName ?? "").Replace("{slot}", variableBase)))
                    throw new CommandException("터미널 대화의 지시 명령이 유효하지 않습니다: " + step.id);
                step.onComplete.Validate();
                if ((step.discoveries ?? Array.Empty<string>()).Any(string.IsNullOrWhiteSpace) ||
                    (step.reports ?? Array.Empty<ObservationDefinition>()).Any(report => report == null || report.value == null || !Enum.IsDefined(typeof(InformationKind), report.kind)))
                    throw new CommandException("터미널 대화에서 전달할 자료가 유효하지 않습니다: " + step.id);
                TerminalAnswer[] answers = step.answers ?? Array.Empty<TerminalAnswer>();
                if (answers.Length == 0) continue;
                if (goal.kind != TerminalGoalKind.None || step.lines.Length == 0 ||
                    answers.Any(answer => answer == null || string.IsNullOrEmpty(answer.key) ||
                        !answer.key.All(character => char.IsLetterOrDigit(character) || character == '_')) ||
                    answers.Select(answer => answer.key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != answers.Length)
                    throw new CommandException("터미널 질문의 대사 또는 답변 키가 유효하지 않습니다: " + step.id);
                foreach (TerminalAnswer answer in answers)
                {
                    answer.effects?.Validate();
                    if (answer.reply == null) continue;
                    ValidateLines(answer.reply);
                    lineCount += answer.reply.Length;
                }
            }
            if (lineCount > 1024) throw new CommandException("터미널 대사가 너무 많습니다.");
            onComplete.Validate();
            onCancel?.Validate();
            if ((completionDiscoveries ?? Array.Empty<string>()).Any(string.IsNullOrWhiteSpace) ||
                (completionReports ?? Array.Empty<ObservationDefinition>()).Any(report => report == null || report.value == null || !Enum.IsDefined(typeof(InformationKind), report.kind)))
                throw new CommandException("대화 종료 시 전달할 자료가 유효하지 않습니다.");
            ValidateRoutes();
        }

        private void ValidateRoutes()
        {
            var ids = new HashSet<string>(steps.Select(step => step.id), StringComparer.Ordinal);
            if (EntryStep == null || steps.Any(step => !string.IsNullOrEmpty(step.nextStepId) && !ids.Contains(step.nextStepId) ||
                (step.answers ?? Array.Empty<TerminalAnswer>()).Any(answer => !string.IsNullOrEmpty(answer.nextStepId) && !ids.Contains(answer.nextStepId))))
                throw new CommandException("대화의 시작 또는 다음 단계가 존재하지 않습니다.");
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            void Visit(TerminalConversationStep step)
            {
                if (step == null || visited.Contains(step.id)) return;
                if (!visiting.Add(step.id)) throw new CommandException("대화 분기가 순환합니다: " + step.id);
                if ((step.answers?.Length ?? 0) > 0)
                    foreach (TerminalAnswer answer in step.answers) Visit(NextStep(step, answer.key));
                else Visit(NextStep(step));
                visiting.Remove(step.id); visited.Add(step.id);
            }
            Visit(EntryStep);
            if (visited.Count != steps.Length)
                throw new CommandException("시작 지점에서 이어지지 않는 대화 단계가 있습니다.");
        }

        private static void ValidateLines(IEnumerable<TerminalDialogueLine> lines)
        {
            foreach (TerminalDialogueLine line in lines)
                if (line == null || line.text == null || line.text.Length > 4096 || !Finite(line.charactersPerSecond) || line.charactersPerSecond <= 0 ||
                    !Finite(line.pauseAfter) || line.pauseAfter < 0 || !Finite(line.effectSeconds) || line.effectSeconds < 0 || !Enum.IsDefined(typeof(TerminalEmotion), line.emotion))
                    throw new CommandException("터미널 대사의 문구/출력 속도가 유효하지 않습니다.");
        }
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
    public enum TerminalConnectionNotice { None, Started, Ended }

    [Serializable] public sealed class TerminalConversationLog
    {
        public string text = "", textKey = "", speaker = "", speakerKey = "", englishCommand = "", koreanCommand = "";
        public string suffix = "";
        public int visibleElements, consoleStartElement;
        public long consoleOrder;
        public bool complete, authored, commandResult, linkedResult;
        public TerminalConnectionNotice connectionNotice;
        public TerminalConversationLog Copy() => (TerminalConversationLog)MemberwiseClone();
    }
    [Serializable] public sealed class TerminalActionProof
    {
        public string targetId, operation; public int arguments;
        public TerminalActionProof Copy() => (TerminalActionProof)MemberwiseClone();
    }
    [Serializable] public sealed class TerminalConversationProgress
    {
        public string id = "", stepId = "", slotName = "", answerKey = "";
        public TerminalConversationPhase phase;
        public int deviations, pendingIndex, activeLog = -1;
        public bool reply, goalMetWhileSpeaking, receiving, disconnected, endScreenOpen;
        public double elapsed, redialRemaining;
        public List<TerminalDialogueLine> pending = new List<TerminalDialogueLine>();
        public List<TerminalConversationLog> log = new List<TerminalConversationLog>();
        public List<TerminalActionProof> performed = new List<TerminalActionProof>();
        public List<string> completedStepIds = new List<string>();
        public TerminalConversationProgress Copy() => new TerminalConversationProgress { id = id, stepId = stepId, slotName = slotName, answerKey = answerKey, phase = phase, deviations = deviations,
            pendingIndex = pendingIndex, activeLog = activeLog, reply = reply, goalMetWhileSpeaking = goalMetWhileSpeaking, receiving = receiving, elapsed = elapsed,
            disconnected = disconnected, redialRemaining = redialRemaining, endScreenOpen = endScreenOpen,
            pending = pending.Select(l => l.Copy()).ToList(), log = log.Select(l => l.Copy()).ToList(), performed = performed.Select(p => p.Copy()).ToList(),
            completedStepIds = (completedStepIds ?? new List<string>()).ToList() };
    }
    internal sealed class TerminalCommandTrace
    {
        public string keyword, argument, assigned;
        public TerminalAnswer answer;
        public readonly List<TerminalActionProof> actions = new List<TerminalActionProof>();
    }

    public sealed partial class KernelRuntime
    {
        private const string AnswerPromptKey = "terminal.dialogue.answer.options";
        private const double ReceptionSeconds = 0.45;
        private readonly Dictionary<string, TerminalConversationDefinition> terminalConversations = new Dictionary<string, TerminalConversationDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, TerminalConversationProgress> terminalConversationProgress = new Dictionary<string, TerminalConversationProgress>(StringComparer.Ordinal);
        private string activeTerminalConversation;
        private long terminalConversationRevision;
        private TerminalCommandTrace terminalCommandTrace;
        private TerminalConversationProgress Conversation => activeTerminalConversation != null && terminalConversationProgress.TryGetValue(activeTerminalConversation, out var p) && terminalConversations.ContainsKey(p.id) ? p : null;
        private TerminalConversationDefinition ConversationDefinition => Conversation != null ? terminalConversations[Conversation.id] : null;
        private TerminalConversationStep ConversationStep => ConversationDefinition?.steps.FirstOrDefault(s => s.id == Conversation.stepId);
        public string TerminalConversationId => Conversation?.id;
        public long TerminalConversationRevision => terminalConversationRevision;
        private static bool HasConversationInProgress(TerminalConversationProgress progress) => progress != null &&
            (progress.phase == TerminalConversationPhase.Introducing || progress.phase == TerminalConversationPhase.Speaking ||
                progress.phase == TerminalConversationPhase.AwaitingCommand);
        // The scripted steps are over during a live interview. The contact page stays
        // active, but the clock, Thread reports and subsequent story conditions can run.
        private static bool IsActiveConversation(TerminalConversationProgress progress) =>
            progress?.phase == TerminalConversationPhase.OnCall || HasConversationInProgress(progress) && !progress.disconnected;
        private bool InterviewOpen => Conversation?.phase == TerminalConversationPhase.OnCall;
        private bool ScriptedConversationActive => HasConversationInProgress(Conversation) && !Conversation.disconnected;
        public bool TerminalLineInProgress => TerminalConversationActive && Conversation.phase == TerminalConversationPhase.Speaking;
        private bool TerminalIntroducing => TerminalConversationActive && Conversation.phase == TerminalConversationPhase.Introducing;
        public bool TerminalConversationActive => IsActiveConversation(Conversation);
        public bool TerminalConversationCompleted => Conversation?.phase == TerminalConversationPhase.Completed;
        public bool TerminalConversationEnded => TerminalConversationCompleted || Conversation?.phase == TerminalConversationPhase.Cancelled;
        public bool TerminalConversationSuspended => Conversation?.disconnected == true;
        public bool TerminalInputLocked => TerminalIntroducing;
        public bool TerminalCanContinueLine => TerminalLineInProgress && ConversationDefinition.advanceWithEnter;
        public string TerminalIntroductionTitle => TerminalIntroducing ? ConversationDefinition.introductionTitle : null;
        public string TerminalIntroductionSubtitle => TerminalIntroducing ? ConversationDefinition.introductionSubtitle : null;
        public bool TerminalLineUsesEnter
        {
            get
            {
                if (!TerminalCanContinueLine) return false;
                TerminalConversationProgress progress = Conversation;
                if (progress.receiving) return false;
                // Once the goal has been met, finish the authored instructions
                // at their normal pace without requiring another acknowledgement.
                if (progress.goalMetWhileSpeaking) return false;
                if (progress.pendingIndex + 1 < progress.pending.Count) return true;
                TerminalConversationStep step = ConversationStep;
                if (progress.reply || IsUnanswered(step) || GoalRequiresInput(step.goal)) return false;
                TerminalConversationDefinition definition = ConversationDefinition;
                for (TerminalConversationStep next = definition.NextStep(step, progress.answerKey); next != null; next = definition.NextStep(next))
                {
                    if (next.lines.Length > 0) return true;
                    if (GoalRequiresInput(next.goal) || (next.answers?.Length ?? 0) > 0) break;
                }
                return false;
            }
        }
        public bool TerminalConversationPausesWorld => ScriptedConversationActive && ConversationDefinition.pauseWorld || terminalConversations.Values.Any(GuidedConversationWaiting);
        private bool GuidedConversationWaiting(TerminalConversationDefinition definition)
        {
            if (!definition.pauseWorld || !definition.replacesStartupGuide) return false;
            TerminalConversationProgress progress = terminalConversationProgress[definition.id];
            if (progress.disconnected) return true;
            if (progress.phase != TerminalConversationPhase.Dormant) return false;
            // Keep the first appointment waiting while the player acknowledges the introductory mail.
            if (definition.connectionMode == TerminalConnectionMode.Incoming) return ConversationScheduled(definition);
            return !string.IsNullOrEmpty(definition.requiredMailRead) && CanOpenNewConversation(definition);
        }
        public bool TerminalUsesGuidedStartup => terminalConversations.Values.Any(d => d.replacesStartupGuide);
        public string TerminalExpectedCommand => ConversationStep == null ? "" : ExpectedCommand(ConversationStep.goal, Conversation, Language);
        public TerminalGoalKind TerminalExpectedGoal => TerminalConversationActive && Conversation.phase == TerminalConversationPhase.AwaitingCommand ? ConversationStep.goal.kind : TerminalGoalKind.None;
        public string TerminalInputPromptStepId
        {
            get
            {
                if (InterviewOpen) return Conversation.stepId;
                if (!TerminalConversationActive || Conversation.phase != TerminalConversationPhase.AwaitingCommand) return null;
                TerminalConversationStep step = ConversationStep;
                if (step.answers.Length > 0) return step.id;
                switch (step.goal.kind)
                {
                    case TerminalGoalKind.Help:
                    case TerminalGoalKind.BindReference:
                    case TerminalGoalKind.Invoke:
                    case TerminalGoalKind.Free:
                        return step.id;
                    default:
                        return null;
                }
            }
        }
        private TerminalAnswer[] WaitingAnswers => TerminalConversationActive && Conversation.phase == TerminalConversationPhase.AwaitingCommand ?
            ConversationStep.answers : Array.Empty<TerminalAnswer>();
        public bool TerminalAwaitingAnswer => WaitingAnswers.Length > 0;
        public IEnumerable<string> TerminalAnswerKeys => WaitingAnswers.Select(answer => answer.key);
        public string TerminalAnswerUsage => string.Join(" / ", TerminalAnswerKeys);
        private string AnswerPromptChoices => " " + string.Concat(TerminalAnswerKeys.Select(key => "[" + key + "]"));
        public string TerminalAnswerLabel => Text(AnswerPromptKey, "대답>");
        public string TerminalAnswerPrompt => TerminalAwaitingAnswer ? TerminalAnswerLabel + AnswerPromptChoices : "";
        public string TerminalQuestion => TerminalAwaitingAnswer ? string.Join("\n\n", ConversationStep.lines.Select(line =>
            ObjectReferenceText.PlainText(Texts.Resolve(line.textKey, line.text, DisplayLanguage)).Replace("{slot}", Conversation.slotName).Replace("{command}", TerminalExpectedCommand))) : "";
        public bool IsTerminalAnswerKey(string key) => FindWaitingAnswer(key) != null;

        // A missing restriction means ordinary story permissions apply. A dormant tutorial starts with help alone.
        private IEnumerable<TerminalCommandGoal> TutorialGoals()
        {
            if (IsDayEnded || (!string.IsNullOrEmpty(StoryStartFact) && !AwaitingAssignment)) return null;
            TerminalConversationDefinition tutorial = terminalConversations.Values.FirstOrDefault(definition =>
                definition.unlockCommandsByStep && Day >= definition.firstDay && Day <= definition.lastDay &&
                !TerminalConversationRequirementMet(definition.id) &&
                terminalConversationProgress[definition.id].phase != TerminalConversationPhase.Cancelled && definition.condition.Matches(this));
            if (tutorial == null) return null;
            TerminalConversationProgress progress = terminalConversationProgress[tutorial.id];
            string step = progress.stepId;
            if (tutorial.HasExplicitRoutes)
                return tutorial.steps.Where(item => item.id == step || progress.completedStepIds.Contains(item.id)).Select(item => item.goal);
            int current = Array.FindIndex(tutorial.steps, item => item.id == step);
            return tutorial.steps.Take(current + 1).Select(item => item.goal);
        }

        private static bool HasTutorialPermission(IEnumerable<TerminalCommandGoal> goals, TerminalGoalKind kind) =>
            goals == null || goals.Any(goal => goal.kind == kind);

        private static bool TutorialAllowsOperation(IEnumerable<TerminalCommandGoal> goals, Entity target, Operation operation, int arguments) =>
            goals == null || goals.Any(goal => goal.kind == TerminalGoalKind.Invoke && goal.targetId == target.Id &&
                goal.operation == operation.Code && (goal.argumentCount < 0 || goal.argumentCount == arguments));

        public bool CanUseTerminalKeyword(string keyword)
        {
            switch (keyword)
            {
                case "answer": return TerminalAwaitingAnswer;
                case "code": case "save": return false;
                case "free": return HasTutorialPermission(TutorialGoals(), TerminalGoalKind.Free);
                default: return true;
            }
        }

        private string TutorialPermissionMessage => Language == CommandLocale.Korean ?
            "아직 이 명령의 권한이 열리지 않았습니다." : "This command is not unlocked yet.";

        private string TutorialHelp()
        {
            var goals = TutorialGoals();
            if (goals == null) return null;
            string help = CommandVocabulary.KeywordName("help", Language);
            IEnumerable<string> commands = goals.Select(goal => ExpectedCommand(goal, Conversation, Language))
                .Where(command => !string.IsNullOrEmpty(command)).Prepend(help);
            if (TerminalAwaitingAnswer) commands = commands.Append(TerminalAnswerPrompt);
            return (Language == CommandLocale.Korean ? "사용 가능한 명령\n" : "Available commands\n") + string.Join("\n", commands.Distinct());
        }

        private void RequireTutorialStatementPermission(Statement statement)
        {
            var goals = TutorialGoals();
            if (goals == null) return;
            Expression value = statement.Value;
            if (statement.AssignPath != null || !string.IsNullOrEmpty(statement.DeclaredType) || value.Path == null)
                throw new CommandException(TutorialPermissionMessage);
            if (!value.IsCall && value.Path.Length == 1 && !protocols.ContainsKey(value.Path[0]) &&
                HasTutorialPermission(goals, TerminalGoalKind.BindReference)) return;
            if (!value.IsCall || statement.Assign != null || value.Path.Length != 2 || !HasTutorialPermission(goals, TerminalGoalKind.Invoke) ||
                value.Arguments.Any(argument => argument.IsCall || argument.Elements != null || argument.Path?.Length > 1))
                throw new CommandException(TutorialPermissionMessage);
            Entity target = ResolveEntity(new[] { value.Path[0] }, null);
            Datum[] arguments = value.Arguments.Select(argument => Evaluate(argument, null, null)).ToArray();
            Operation operation = ResolveOperation(target, value.Path[1], arguments, null);
            if (!TutorialAllowsOperation(goals, target, operation, arguments.Length)) throw new CommandException(TutorialPermissionMessage);
        }

        private TerminalAnswer FindWaitingAnswer(string key) =>
            WaitingAnswers.FirstOrDefault(answer => string.Equals(answer.key, key, StringComparison.OrdinalIgnoreCase));
        public double TerminalDisturbance
        {
            get
            {
                TerminalConversationProgress p = Conversation;
                if (!TerminalLineInProgress || p.receiving || p.pendingIndex >= p.pending.Count || p.log[p.activeLog].complete) return 0;
                TerminalDialogueLine line = p.pending[p.pendingIndex];
                return line.emotion != TerminalEmotion.Angry || line.effectSeconds <= 0 ? 0 : Math.Max(0, 1 - p.elapsed / line.effectSeconds);
            }
        }
        public void RegisterTerminalConversation(TerminalConversationDefinition definition)
        {
            if (definition == null) throw new CommandException("터미널 대화가 비어 있습니다.");
            definition.Validate();
            foreach (TerminalConversationStep step in definition.steps)
                if ((step.goal.kind == TerminalGoalKind.BindReference || step.goal.kind == TerminalGoalKind.Invoke) && Entity(step.goal.targetId) == null)
                    throw new CommandException("대화 단계의 명령 대상이 없습니다: " + step.goal.targetId);
            foreach (var (discoveries, reports) in definition.steps.Select(step => (step.discoveries, step.reports))
                .Append((definition.completionDiscoveries, definition.completionReports)))
            {
                IEnumerable<string> ids = (discoveries ?? Array.Empty<string>()).Concat(
                    (reports ?? Array.Empty<ObservationDefinition>()).Select(report => report.subjectId).Where(id => !string.IsNullOrEmpty(id)));
                foreach (string id in ids)
                    if (Entity(id) == null) throw new CommandException("터미널 대화가 참조하는 자료가 없습니다: " + id);
                foreach (ObservationDefinition report in reports ?? Array.Empty<ObservationDefinition>())
                    if (report.useCurrentField && Entity(report.subjectId)?.GetVariableDefinition(report.field) == null)
                        throw new CommandException("터미널 대화에서 관측할 변수가 없습니다: " + report.field);
            }
            if (terminalConversations.ContainsKey(definition.id)) throw new CommandException("터미널 대화 ID가 중복됩니다: " + definition.id);
            terminalConversations.Add(definition.id, definition.Copy());
            if (!terminalConversationProgress.ContainsKey(definition.id)) terminalConversationProgress.Add(definition.id, new TerminalConversationProgress { id = definition.id });
        }
        public TerminalConversationProgress ConversationProgress(string id) => id != null && terminalConversationProgress.TryGetValue(id, out var state) ? state.Copy() : null;
        private bool TerminalConversationRequirementMet(string id) => string.IsNullOrEmpty(id) ||
            terminalConversationProgress.TryGetValue(id, out TerminalConversationProgress progress) &&
            (progress.phase == TerminalConversationPhase.Completed || progress.phase == TerminalConversationPhase.OnCall);
        private bool ConversationScheduled(TerminalConversationDefinition definition) =>
            Day >= definition.firstDay && Day <= definition.lastDay && definition.condition.Matches(this);
        private bool CanOpenNewConversation(TerminalConversationDefinition definition) => ConversationScheduled(definition) &&
            (string.IsNullOrEmpty(definition.requiredMailRead) || IsMailRead(definition.requiredMailRead)) &&
            (string.IsNullOrEmpty(definition.requiredMailAccepted) || IsMailAccepted(definition.requiredMailAccepted)) &&
            (string.IsNullOrEmpty(definition.requiredMailChoice) || SelectedMailChoice(definition.requiredMailRead) == definition.requiredMailChoice);

        public void EnterTerminalPage(string pageId)
        {
            if (TerminalConversationActive || IsDayEnded || TerminalIncomingConnectionId != null || TerminalEndedConnectionId != null) return;
            foreach (TerminalConversationDefinition definition in terminalConversations.Values)
                if (definition.pageId == pageId && definition.connectionMode == TerminalConnectionMode.OnPageOpen &&
                    terminalConversationProgress[definition.id].phase == TerminalConversationPhase.Dormant && CanOpenNewConversation(definition))
                { StartTerminalConversation(definition.id); return; }
        }
        public void StartTerminalConversation(string id)
        {
            if (!terminalConversations.TryGetValue(id ?? "", out var definition)) throw new CommandException("터미널 대화가 없습니다: " + id);
            if (ScriptedConversationActive || terminalConversationProgress[id].phase != TerminalConversationPhase.Dormant) return;
            if (InterviewOpen) DisconnectTerminalConversation(Conversation.id);
            var p = terminalConversationProgress[id]; activeTerminalConversation = id;
            string basis = Language == CommandLocale.Korean && !string.IsNullOrEmpty(definition.koreanVariableBase) ?
                definition.koreanVariableBase : definition.variableBase;
            string candidate = basis;
            int suffix = 2;
            while (true)
            {
                try { CheckName(candidate); if (!data.ContainsKey(candidate)) break; }
                catch (CommandException) { }
                candidate = basis + suffix++;
            }
            p.slotName = candidate; p.stepId = definition.EntryStep.id;
            AddTerminalConnectionNotice(TerminalConnectionNotice.Started);
            if (string.IsNullOrWhiteSpace(definition.introductionTitle)) BeginConversationSpeech(ConversationStep.lines, false);
            else p.phase = TerminalConversationPhase.Introducing;
            ConversationChanged(true);
        }
        public void CompleteTerminalIntroduction(string conversationId)
        {
            if (!TerminalIntroducing || Conversation.id != conversationId) return;
            BeginConversationSpeech(ConversationStep.lines, false);
            ConversationChanged(true);
        }
        private void ConversationChanged(bool save)
        { terminalConversationRevision++; if (save) { Revision++; NarrativeUpdated(); } }
        private string GoalDataName(TerminalCommandGoal goal, TerminalConversationProgress p) => (goal.dataName ?? "").Replace("{slot}", p.slotName);
        private string ExpectedCommand(TerminalCommandGoal goal, TerminalConversationProgress p, CommandLocale locale)
        {
            string name = GoalDataName(goal, p);
            if (goal.kind == TerminalGoalKind.Help) return CommandVocabulary.KeywordName("help", locale);
            if (goal.kind == TerminalGoalKind.Free) return CommandVocabulary.KeywordName("free", locale) + " " + name;
            Entity target = Entity(goal.targetId); string receiver = target?.NameFor(locale) ?? goal.targetId;
            if (goal.kind == TerminalGoalKind.BindReference) return name + " = " + receiver;
            if (goal.kind == TerminalGoalKind.Invoke)
            {
                if (goal.preferVariable && data.TryGetValue(name, out DataSlot slot) && slot.value.CanReferenceEntity && slot.value.id == goal.targetId) receiver = name;
                Operation operation = target?.EffectiveOperations.FirstOrDefault(o => o.Code == goal.operation && (goal.argumentCount < 0 || o.Parameters.Length == goal.argumentCount));
                return receiver + "." + (operation?.NameFor(locale) ?? goal.operation) + "(" + (goal.argumentCount > 0 ? "..." : "") + ")";
            }
            return "";
        }
        private const string SlotPlaceholder = "{slot}";
        private const string CommandPlaceholder = "{command}";
        private static readonly Regex ExamplePlaceholders = new Regex(@"\{command\}|\{slot\}(?:[ \t]*=)?");

        private TerminalTranscript ConversationText(TerminalConversationLog entry, TerminalConversationProgress p, bool styleForConsole = false)
        {
            bool korean = Language == CommandLocale.Korean;
            string command = (korean ? entry.koreanCommand : entry.englishCommand) ?? "";
            // Older saves keep the generated lesson command alongside the dialogue.
            int separator = command.IndexOf(' ');
            string keyword = separator >= 0 ? CommandVocabulary.Keyword(command.Substring(0, separator)) : null;
            if (keyword == "save" || keyword == "code")
                command = command.Contains("=") ? command.Substring(separator + 1) : p.slotName + " =";
            command = command.TrimEnd(';');
            string slotName = p.slotName ?? "";
            string template = Texts.Resolve(entry.textKey, entry.text, DisplayLanguage);
            string text = template.Replace(SlotPlaceholder, slotName).Replace(CommandPlaceholder, command) + entry.suffix;
            ObjectReferenceText content = entry.authored || entry.linkedResult || !string.IsNullOrEmpty(entry.textKey) ? ObjectReferenceText.Parse(text) : new ObjectReferenceText(text);
            if (!styleForConsole || !entry.authored) return new TerminalTranscript(content);

            // Locate the examples in visible text so object markup does not offset the frame.
            var examples = new List<(int, int)>();
            int offset = 0;
            foreach (Match token in ExamplePlaceholders.Matches(ObjectReferenceText.PlainText(template)))
            {
                bool commandToken = token.Value == CommandPlaceholder;
                int length = commandToken ? command.Length : slotName.Length + token.Length - SlotPlaceholder.Length;
                if (length > 0 && (commandToken || token.Length > SlotPlaceholder.Length)) examples.Add((token.Index + offset, length));
                offset += length - token.Length;
            }
            return TerminalTranscript.Spoken(content, examples);
        }
        private int AddConversationLog(TerminalConversationLog entry) => AddConversationLog(Conversation, entry);
        private int AddConversationLog(TerminalConversationProgress p, TerminalConversationLog entry)
        {
            entry.consoleOrder = NextConsoleOrder();
            if (p.log.Count >= 128)
            {
                int removed = p.activeLog == 0 ? 1 : 0; p.log.RemoveAt(removed);
                if (p.activeLog > removed) p.activeLog--;
            }
            p.log.Add(entry); ConversationChanged(false); return p.log.Count - 1;
        }

        private void AddTerminalConnectionNotice(TerminalConnectionNotice notice)
        {
            var entry = new TerminalConversationLog { connectionNotice = notice, complete = true };
            AddConversationLog(entry);
            RecordGeneral(new TerminalConsoleEntry { order = entry.consoleOrder, conversationId = Conversation.id, notice = notice });
        }
        private void BeginConversationSpeech(IEnumerable<TerminalDialogueLine> lines, bool reply)
        {
            var p = Conversation;
            bool followUp = p.phase == TerminalConversationPhase.Speaking || p.phase == TerminalConversationPhase.AwaitingCommand;
            p.pending = lines.Select(l => l.Copy()).ToList(); p.pendingIndex = 0; p.reply = reply; p.activeLog = -1;
            if (p.pending.Count == 0) { ReadyForConversationCommand(); return; }
            p.phase = TerminalConversationPhase.Speaking; BeginConversationLine(followUp);
        }
        private void BeginConversationLine(bool receiving)
        {
            var p = Conversation; TerminalDialogueLine line = p.pending[p.pendingIndex];
            p.elapsed = 0; p.activeLog = -1; p.receiving = receiving;
            bool hasSpeaker = !string.IsNullOrEmpty(line.speaker) || !string.IsNullOrEmpty(line.speakerKey);
            p.activeLog = AddConversationLog(new TerminalConversationLog { text = line.text, textKey = line.textKey,
                speaker = hasSpeaker ? line.speaker : ConversationDefinition.speaker, speakerKey = hasSpeaker ? line.speakerKey : ConversationDefinition.speakerKey,
                englishCommand = ExpectedCommand(ConversationStep.goal, p, CommandLocale.English), koreanCommand = ExpectedCommand(ConversationStep.goal, p, CommandLocale.Korean), authored = true });
        }
        public void AdvanceTerminalConversation(double seconds, bool visible = true)
        {
            if (!TerminalConversationActive || !visible || seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return;
            if (Conversation?.phase == TerminalConversationPhase.AwaitingCommand && ConversationStep.goal.kind == TerminalGoalKind.StoryCondition && ConversationStep.goal.condition.Matches(this)) CompleteConversationStep();
            int budget = 4096;
            while (TerminalLineInProgress && seconds > 0 && budget-- > 0)
            {
                var p = Conversation;
                if (p.receiving)
                {
                    double remaining = Math.Max(0, ReceptionSeconds - p.elapsed);
                    if (seconds < remaining) { p.elapsed += seconds; break; }
                    seconds -= remaining;
                    p.elapsed = 0; p.receiving = false;
                    ConversationChanged(false);
                    continue;
                }
                var line = p.pending[p.pendingIndex]; var entry = p.log[p.activeLog];
                if (entry.complete)
                {
                    if (TerminalLineUsesEnter) break;
                    FinishTerminalLine();
                    ConversationChanged(false);
                    continue;
                }
                string text = ConversationText(entry, p).Text; int length = StringInfo.ParseCombiningCharacters(text).Length;
                bool waitForEnter = TerminalLineUsesEnter;
                bool handsOffToInput = ConversationDefinition.advanceWithEnter && !waitForEnter &&
                    (p.reply || IsUnanswered(ConversationStep) || (!p.goalMetWhileSpeaking && GoalRequiresInput(ConversationStep.goal)));
                double duration = length / line.charactersPerSecond + (handsOffToInput ? 0 : line.pauseAfter);
                double used = Math.Min(seconds, Math.Max(0, duration - p.elapsed)); p.elapsed += used; seconds -= used;
                int visibleElements = Math.Min(length, (int)Math.Min(int.MaxValue, Math.Floor(p.elapsed * line.charactersPerSecond)));
                if (visibleElements != entry.visibleElements)
                {
                    entry.visibleElements = visibleElements;
                    EncounterConversationLine(entry, p);
                    ConversationChanged(false);
                }
                if (p.elapsed + 0.0000001 < duration) break;
                entry.complete = true;
                EncounterConversationLine(entry, p);
                if (!waitForEnter) FinishTerminalLine();
                ConversationChanged(false);
            }
        }
        public bool ContinueTerminalLine()
        {
            if (!TerminalCanContinueLine) return false;
            // Consume an extra press while the next message is arriving.
            if (Conversation.receiving) return true;
            TerminalConversationLog line = Conversation.log[Conversation.activeLog];
            if (line.complete || !TerminalLineUsesEnter)
            {
                line.complete = true;
                EncounterConversationLine(line, Conversation);
                FinishTerminalLine();
            }
            else
            {
                line.complete = true;
                EncounterConversationLine(line, Conversation);
            }
            ConversationChanged(false);
            return true;
        }
        private void EncounterConversationLine(TerminalConversationLog entry, TerminalConversationProgress progress)
        {
            if (progress.receiving || !entry.authored) return;
            ObjectReferenceText content = ConversationText(entry, progress).Content;
            int[] elements = StringInfo.ParseCombiningCharacters(content.Text);
            int length = entry.complete || entry.visibleElements >= elements.Length ? content.Text.Length : elements[entry.visibleElements];
            string source = ObjectReferenceText.PlainText(Texts.Resolve(entry.speakerKey, entry.speaker, DisplayLanguage));
            EncounterTextReferences(content, source, length);
            if (length > 0 || entry.complete)
                EncounterTextReferences(ObjectReferenceText.Parse(Texts.Resolve(entry.speakerKey, entry.speaker, DisplayLanguage)), source);
        }

        private void FinishTerminalLine()
        {
            TerminalConversationProgress p = Conversation;
            p.activeLog = -1; p.pendingIndex++;
            if (p.pendingIndex < p.pending.Count) BeginConversationLine(receiving: true);
            else ReadyForConversationCommand();
        }
        private bool ConversationGoalSatisfied(TerminalCommandGoal goal)
        {
            var p = Conversation; string name = GoalDataName(goal, p);
            if (goal.kind == TerminalGoalKind.BindReference) return data.TryGetValue(name, out DataSlot slot) && slot.value.CanReferenceEntity && slot.value.id == goal.targetId;
            if (goal.kind == TerminalGoalKind.Free) return !data.ContainsKey(name);
            if (goal.kind == TerminalGoalKind.Invoke) return p.performed.Any(a => a.targetId == goal.targetId && a.operation == goal.operation && (goal.argumentCount < 0 || a.arguments == goal.argumentCount));
            return goal.kind == TerminalGoalKind.StoryCondition && goal.condition.Matches(this);
        }
        private bool IsUnanswered(TerminalConversationStep step) =>
            step.answers.Length > 0 && string.IsNullOrEmpty(Conversation.answerKey);

        private bool GoalRequiresInput(TerminalCommandGoal goal) =>
            goal.kind != TerminalGoalKind.None && goal.kind != TerminalGoalKind.Allocate && (!goal.acceptExisting || !ConversationGoalSatisfied(goal));

        private void ReadyForConversationCommand()
        {
            var p = Conversation; p.pending.Clear(); p.pendingIndex = 0; p.activeLog = -1; p.elapsed = 0; p.receiving = false;
            if (p.reply)
            {
                p.reply = false;
                if (!p.goalMetWhileSpeaking) { p.phase = TerminalConversationPhase.AwaitingCommand; return; }
            }
            TerminalConversationStep step = ConversationStep;
            if (IsUnanswered(step))
            {
                p.phase = TerminalConversationPhase.AwaitingCommand;
                AddConversationLog(new TerminalConversationLog
                {
                    text = "대답>",
                    textKey = AnswerPromptKey,
                    suffix = AnswerPromptChoices,
                    complete = true
                });
                ConversationChanged(true);
                return;
            }
            if (p.goalMetWhileSpeaking || !GoalRequiresInput(step.goal)) CompleteConversationStep();
            else p.phase = TerminalConversationPhase.AwaitingCommand;
        }
        private void CompleteConversationStep()
        {
            var p = Conversation; var definition = ConversationDefinition; var step = ConversationStep;
            TerminalConversationStep next = definition.NextStep(step, p.answerKey);
            // A saved lesson can move ahead of commands the player already
            // finished. Follow the updated route without replaying those goals.
            if (definition.unlockCommandsByStep)
                while (next != null && p.completedStepIds.Contains(next.id))
                    next = definition.NextStep(next);
            if (!string.IsNullOrEmpty(p.answerKey))
                ApplyStoryEffects(step.answers.FirstOrDefault(answer => answer.key == p.answerKey)?.effects);
            if (!p.completedStepIds.Contains(step.id)) p.completedStepIds.Add(step.id);
            p.answerKey = "";
            p.goalMetWhileSpeaking = false;
            string source = ObjectReferenceText.PlainText(Texts.Resolve(definition.speakerKey, definition.speaker, DisplayLanguage));
            foreach (string id in step.discoveries) Discover(id, source);
            foreach (ObservationDefinition report in step.reports) Observe(report);
            ApplyStoryEffects(step.onComplete);
            if (next == null)
            {
                foreach (string id in definition.completionDiscoveries) Discover(id, source);
                foreach (ObservationDefinition report in definition.completionReports) Observe(report);
                p.phase = definition.stayConnected ? TerminalConversationPhase.OnCall : TerminalConversationPhase.Completed;
                p.endScreenOpen = !definition.stayConnected && definition.keepEndScreen;
                p.activeLog = -1;
                if (!definition.stayConnected) AddTerminalConnectionNotice(TerminalConnectionNotice.Ended);
                definition.onComplete.Validate();
                ApplyStoryEffects(definition.onComplete);
            }
            else { p.stepId = next.id; BeginConversationSpeech(next.lines, false); }
            CheckCaseOutcomes();
            ConversationChanged(true);
        }
        private ExecutionResult PrepareTerminalAnswer(string[] words)
        {
            if (!TerminalAwaitingAnswer)
                return ExecutionResult.Error(Text("terminal.dialogue.answer.none", "지금 답할 질문이 없습니다."));
            TerminalAnswer selected = words.Length == 2 ? FindWaitingAnswer(words[1]) : null;
            if (selected == null)
                return ExecutionResult.Error(Text("terminal.dialogue.answer.invalid", "표시된 선택지 중 하나를 입력하세요.") + " " + TerminalAnswerUsage);
            return AcceptTerminalAnswer(selected);
        }

        private ExecutionResult AcceptTerminalAnswer(TerminalAnswer selected)
        {
            terminalCommandTrace.answer = selected;
            return ExecutionResult.Ok(Text("terminal.dialogue.answer.sent", "응답을 전송했습니다."));
        }

        private void ObserveTerminalCommand(TerminalCommandTrace trace, ExecutionResult result)
        {
            var p = Conversation; var goal = ConversationStep.goal; string name = GoalDataName(goal, p);
            if (!result.Success) return; // Typos and failed actions are not disobedience.
            foreach (TerminalActionProof proof in trace.actions)
                if (!p.performed.Any(a => a.targetId == proof.targetId && a.operation == proof.operation && a.arguments == proof.arguments)) p.performed.Add(proof.Copy());
            if (TerminalAwaitingAnswer)
            {
                if (trace.answer != null)
                {
                    p.answerKey = trace.answer.key;
                    BeginConversationSpeech(trace.answer.reply, false);
                    ConversationChanged(true);
                }
                return;
            }
            bool matched = goal.kind == TerminalGoalKind.Help && trace.keyword == "help" ||
                goal.kind == TerminalGoalKind.Free && trace.keyword == "free" && trace.argument == name || goal.kind == TerminalGoalKind.BindReference && trace.assigned == name && result.Value.CanReferenceEntity && result.Value.id == goal.targetId ||
                goal.kind == TerminalGoalKind.Invoke && trace.actions.Any(a => a.targetId == goal.targetId && a.operation == goal.operation && (goal.argumentCount < 0 || a.arguments == goal.argumentCount)) ||
                goal.kind == TerminalGoalKind.StoryCondition && goal.condition.Matches(this);
            if (matched)
            {
                if (TerminalLineInProgress)
                {
                    // The command counts once the player has finished receiving this step's lines.
                    p.goalMetWhileSpeaking = true;
                    ConversationChanged(true);
                }
                else CompleteConversationStep();
                return;
            }
            if (TerminalLineInProgress || trace.keyword == "help") return;
            p.deviations = Math.Min(int.MaxValue - 1, p.deviations) + 1; var definition = ConversationDefinition;
            bool angry = p.deviations >= definition.angryAfter;
            TerminalDialogueLine[] replies = angry ? definition.angryReplies : definition.forgivingReplies;
            if (replies.Length > 0)
            {
                int index = angry ? p.deviations - definition.angryAfter : p.deviations - 1;
                var reply = replies[Math.Min(index, replies.Length - 1)].Copy(); if (angry) reply.emotion = TerminalEmotion.Angry;
                BeginConversationSpeech(new[] { reply }, true);
            }
            ConversationChanged(true);
        }
        public string TerminalConversationTranscript(bool includeAnswerPrompts = true) => TerminalConversationContent(includeAnswerPrompts).Text;

        public ObjectReferenceText TerminalConversationContent(bool includeAnswerPrompts = true) =>
            ObjectReferenceText.Join("\n\n", TerminalConversationLines(includeAnswerPrompts, false).Select(line => line.Content));

        public TerminalTranscript TerminalConversationForConsole() => JoinConsoleLines(TerminalConversationLines(false, true));

        private static TerminalTranscript JoinConsoleLines(IEnumerable<TerminalTranscript> lines)
        {
            var parts = new List<TerminalTranscript>();
            foreach (TerminalTranscript line in lines)
            {
                if (line == null || line.Text.Length == 0 && line.CursorIndex < 0) continue;
                if (parts.Count > 0) parts.Add(new TerminalTranscript(line.Responses.Count > 0 ? "\n" : "\n\n"));
                parts.Add(line);
            }
            return TerminalTranscript.Join("", parts);
        }

        private IEnumerable<TerminalTranscript> TerminalConversationLines(bool includeAnswerPrompts, bool styleForConsole)
        {
            var p = Conversation;
            if (p == null) yield break;
            for (int i = 0; i < p.log.Count; i++)
            {
                TerminalTranscript line = FormatConversationEntry(p, i, includeAnswerPrompts, styleForConsole, sessionView: false);
                if (line != null) yield return line;
            }
        }

        private TerminalTranscript FormatConversationEntry(TerminalConversationProgress p, int index, bool includeAnswerPrompts, bool styleForConsole, bool sessionView)
        {
            TerminalConversationLog entry = p.log[index];
            if (entry.connectionNotice != TerminalConnectionNotice.None)
                return styleForConsole ? ConnectionNotice(p.id, entry.connectionNotice) : null;
            // Earlier saves put runtime notifications directly in the conversation journal.
            if (!entry.authored && !entry.commandResult && entry.text.StartsWith("[보고] ", StringComparison.Ordinal)) return null;
            if (!includeAnswerPrompts && entry.textKey == AnswerPromptKey) return null;
            if (p.disconnected && index == p.activeLog && !entry.complete) return null;
            if (p.phase == TerminalConversationPhase.Speaking && p.receiving && index == p.activeLog)
                return new TerminalTranscript(DisplayLanguage == "en" ? "Receiving.." : "수신중..");
            TerminalTranscript line = ConversationText(entry, p, styleForConsole);
            int first = 0;
            if (!entry.complete || sessionView && entry.consoleStartElement > 0)
            {
                int[] elements = StringInfo.ParseCombiningCharacters(line.Text);
                int end = entry.complete || entry.visibleElements >= elements.Length ? line.Text.Length : elements[entry.visibleElements];
                if (sessionView && entry.consoleStartElement > 0)
                    first = Math.Min(end, entry.consoleStartElement >= elements.Length ? line.Text.Length : elements[entry.consoleStartElement]);
                line = line.Slice(first, end - first);
            }
            var parts = new List<TerminalTranscript>();
            if (first == 0 && (!string.IsNullOrEmpty(entry.speaker) || !string.IsNullOrEmpty(entry.speakerKey)))
            {
                ObjectReferenceText speaker = ObjectReferenceText.Parse(Texts.Resolve(entry.speakerKey, entry.speaker, DisplayLanguage));
                string contactName = styleForConsole ? ContactForTerminalConversation(p.id).Name : null;
                if (speaker.Spans.Count != 0 || speaker.Text != contactName)
                {
                    bool prompt = terminalConversations[p.id].useSpeakerPrompt;
                    if (!prompt) parts.Add(new TerminalTranscript("["));
                    parts.Add(new TerminalTranscript(speaker));
                    parts.Add(new TerminalTranscript(prompt ? "> " : "] "));
                }
            }
            parts.Add(line);
            bool typing = !entry.complete && (!sessionView || IsActiveConversation(p) && p.activeLog == index);
            if (typing && !sessionView) parts.Add(new TerminalTranscript("▌"));
            TerminalTranscript displayed = parts.Count == 1 ? line : TerminalTranscript.Join("", parts);
            if (typing && sessionView) displayed = displayed.WithCursor(displayed.Text.Length);
            return entry.commandResult && styleForConsole ? TerminalTranscript.Response(displayed.Content) : displayed;
        }
        private void RestoreTerminalConversations(KernelSnapshot snapshot)
        {
            var restored = new Dictionary<string, TerminalConversationProgress>(StringComparer.Ordinal);
            var revisedSteps = new HashSet<string>(StringComparer.Ordinal);
            foreach (TerminalConversationProgress item in snapshot.terminalConversations ?? Array.Empty<TerminalConversationProgress>())
            {
                if (item == null || string.IsNullOrWhiteSpace(item.id) || restored.ContainsKey(item.id) || !Enum.IsDefined(typeof(TerminalConversationPhase), item.phase) || item.deviations < 0 ||
                    item.pending == null || item.pending.Count > 1024 || item.pending.Any(l => l == null || l.text == null || l.text.Length > 4096 || l.charactersPerSecond <= 0 || double.IsNaN(l.charactersPerSecond) || double.IsInfinity(l.charactersPerSecond) ||
                        l.pauseAfter < 0 || double.IsNaN(l.pauseAfter) || double.IsInfinity(l.pauseAfter) || l.effectSeconds < 0 || double.IsNaN(l.effectSeconds) || double.IsInfinity(l.effectSeconds) || !Enum.IsDefined(typeof(TerminalEmotion), l.emotion)) ||
                    item.log == null || item.performed == null || item.performed.Any(a => a == null || a.targetId == null || a.operation == null || a.arguments < 0) || item.log.Count > 128 || item.pendingIndex < 0 || item.pendingIndex > item.pending.Count ||
                    item.elapsed < 0 || double.IsNaN(item.elapsed) || double.IsInfinity(item.elapsed) ||
                    item.log.Any(l => l == null || l.text == null || l.visibleElements < 0 || !Enum.IsDefined(typeof(TerminalConnectionNotice), l.connectionNotice)) ||
                    (item.completedStepIds ?? new List<string>()).Any(string.IsNullOrWhiteSpace) ||
                    (item.completedStepIds?.Count ?? 0) > 64 ||
                    item.redialRemaining < 0 || double.IsNaN(item.redialRemaining) || double.IsInfinity(item.redialRemaining) || item.disconnected && !HasConversationInProgress(item) ||
                    item.phase == TerminalConversationPhase.Speaking && (item.activeLog < 0 || item.activeLog >= item.log.Count || item.pendingIndex >= item.pending.Count))
                    throw new CommandException("저장된 터미널 대화 상태가 유효하지 않습니다.");
                var state = item.Copy();
                if (terminalConversations.TryGetValue(state.id, out var definition) && HasConversationInProgress(state) && !definition.steps.Any(s => s.id == state.stepId))
                {
                    TerminalConversationStep replacement = definition.steps.FirstOrDefault(s => s.previousIds.Contains(state.stepId));
                    if (replacement == null) { state.phase = TerminalConversationPhase.Completed; state.disconnected = false; state.redialRemaining = 0; }
                    else { state.stepId = replacement.id; revisedSteps.Add(state.id); }
                }
                if (terminalConversations.TryGetValue(state.id, out var currentDefinition) && state.completedStepIds.Count == 0 &&
                    currentDefinition.unlockCommandsByStep && HasConversationInProgress(state))
                {
                    // Older lessons saved just their current sequential step.
                    var previous = new List<string>();
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (TerminalConversationStep step = currentDefinition.EntryStep; step != null && seen.Add(step.id); step = currentDefinition.NextStep(step))
                    {
                        if (step.id == state.stepId) { state.completedStepIds.AddRange(previous); break; }
                        previous.Add(step.id);
                    }
                }
                restored.Add(state.id, state);
            }
            foreach (var definition in terminalConversations.Values)
                if (!restored.ContainsKey(definition.id))
                {
                    string mailToSkip = !string.IsNullOrEmpty(definition.legacyReadMailToSkip) ? definition.legacyReadMailToSkip :
                        definition.skipIfMailAlreadyReadOnExistingSave ? definition.requiredMailRead : null;
                    restored.Add(definition.id, new TerminalConversationProgress { id = definition.id,
                        phase = !string.IsNullOrEmpty(mailToSkip) && IsMailRead(mailToSkip) ? TerminalConversationPhase.Completed : TerminalConversationPhase.Dormant });
                }
            if (restored.Values.Count(p => terminalConversations.ContainsKey(p.id) && IsActiveConversation(p)) > 1)
                throw new CommandException("여러 터미널 대화를 동시에 복원할 수 없습니다.");
            terminalConversationProgress.Clear(); foreach (var item in restored) terminalConversationProgress.Add(item.Key, item.Value);
            activeTerminalConversation = snapshot.activeTerminalConversation;
            TerminalConversationProgress active = restored.Values.FirstOrDefault(p => terminalConversations.ContainsKey(p.id) && IsActiveConversation(p));
            if (active != null) activeTerminalConversation = active.id;
            else if (Conversation == null) activeTerminalConversation = null;
            RestoreConsoleOrders(snapshot.terminalConsole == null);
            if (active != null && revisedSteps.Contains(active.id)) BeginConversationSpeech(ConversationStep.lines, false);
            ConversationChanged(false);
        }
    }
}
