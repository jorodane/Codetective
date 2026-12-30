using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum PlayerAccess { Inherit, Public, Internal }
    public enum QuestStatus { Any = -1, NotStarted, Active, Completed, Failed }
    [Serializable] public sealed class TriggerValue { public string id; public bool value; public TriggerValue Copy() => (TriggerValue)MemberwiseClone(); }
    [Serializable] public sealed class QuestProgress
    {
        public string id; public int stage; public QuestStatus status = QuestStatus.Active;
        public QuestProgress Copy() => (QuestProgress)MemberwiseClone();
    }
    [Serializable] public sealed class QuestRequirement
    {
        public string id; public int minimumStage; public int maximumStage = int.MaxValue; public QuestStatus status = QuestStatus.Any;
        public QuestRequirement Copy() => (QuestRequirement)MemberwiseClone();
    }
    [Serializable] public sealed class StoryCondition
    {
        public string[] triggersOn = Array.Empty<string>();
        public string[] triggersOff = Array.Empty<string>();
        public QuestRequirement[] quests = Array.Empty<QuestRequirement>();
        public CaseCheck[] checks = Array.Empty<CaseCheck>();
        public bool Matches(KernelRuntime runtime) => (triggersOn ?? Array.Empty<string>()).All(runtime.GetTrigger) && (triggersOff ?? Array.Empty<string>()).All(id => !runtime.GetTrigger(id)) &&
            (quests ?? Array.Empty<QuestRequirement>()).All(q => { QuestProgress state = runtime.GetQuest(q.id); return state.stage >= q.minimumStage && state.stage <= q.maximumStage && (q.status == QuestStatus.Any || state.status == q.status); }) &&
            ((checks?.Length ?? 0) == 0 || EvaluateChecks(runtime).Last());
        public StoryCondition Copy() => new StoryCondition { triggersOn = triggersOn?.ToArray() ?? Array.Empty<string>(), triggersOff = triggersOff?.ToArray() ?? Array.Empty<string>(),
            quests = quests?.Select(q => q.Copy()).ToArray() ?? Array.Empty<QuestRequirement>(), checks = checks?.Select(c => c.Copy()).ToArray() ?? Array.Empty<CaseCheck>() };

        public bool[] EvaluateChecks(KernelRuntime runtime)
        {
            CaseCheck[] program = checks ?? Array.Empty<CaseCheck>();
            bool[] values = new bool[program.Length];
            for (int i = 0; i < values.Length; i++) values[i] = program[i].Matches(runtime, values);
            return values;
        }

        internal void ValidateChecks()
        {
            CaseCheck[] program = checks ?? Array.Empty<CaseCheck>();
            for (int i = 0; i < program.Length; i++)
            {
                CaseCheck check = program[i];
                if (check == null || !Enum.IsDefined(typeof(CaseCheckKind), check.kind))
                    throw new CommandException("케이스 조건이 유효하지 않습니다.");
                bool group = check.kind == CaseCheckKind.All || check.kind == CaseCheckKind.Any;
                if ((check.kind == CaseCheckKind.Exposure || check.kind == CaseCheckKind.Suspicion) &&
                    (check.expected == null || check.expected.kind != DataKind.Number ||
                     double.IsNaN(check.expected.number) || double.IsInfinity(check.expected.number)))
                    throw new CommandException("노출도와 의심도 조건에 기준 숫자가 필요합니다.");
                if (group ? check.inputs == null || check.inputs.Length == 0 || check.inputs.Any(index => index < 0 || index >= i) :
                    string.IsNullOrWhiteSpace(check.subject) ||
                    (check.kind == CaseCheckKind.WorldField || check.kind == CaseCheckKind.ReportPageSubmitted) && string.IsNullOrWhiteSpace(check.field))
                    throw new CommandException("케이스 조건의 입력이 유효하지 않습니다: " + check.Description);
            }
        }
    }
    [Serializable] public sealed class StoryEffects
    {
        public bool disconnectReportingThread;
        public TriggerValue[] triggers = Array.Empty<TriggerValue>();
        public QuestProgress[] quests = Array.Empty<QuestProgress>();
        public string[] withdrawEvidence = Array.Empty<string>();
        public string[] releaseReferences = Array.Empty<string>();
        public StoryEffects Copy() => new StoryEffects { disconnectReportingThread = disconnectReportingThread, triggers = triggers?.Select(t => t.Copy()).ToArray() ?? Array.Empty<TriggerValue>(), quests = quests?.Select(q => q.Copy()).ToArray() ?? Array.Empty<QuestProgress>(),
            withdrawEvidence = withdrawEvidence?.ToArray() ?? Array.Empty<string>(), releaseReferences = releaseReferences?.ToArray() ?? Array.Empty<string>() };
        internal bool HasChanges => disconnectReportingThread || (triggers?.Length ?? 0) + (quests?.Length ?? 0) + (withdrawEvidence?.Length ?? 0) + (releaseReferences?.Length ?? 0) > 0;
        internal StoryEffects FollowedBy(StoryEffects next) => new StoryEffects
        {
            disconnectReportingThread = disconnectReportingThread || next.disconnectReportingThread,
            triggers = triggers.Concat(next.triggers).ToArray(), quests = quests.Concat(next.quests).ToArray(),
            withdrawEvidence = withdrawEvidence.Concat(next.withdrawEvidence).ToArray(), releaseReferences = releaseReferences.Concat(next.releaseReferences).ToArray()
        };
        public void Validate()
        {
            if ((triggers ?? Array.Empty<TriggerValue>()).Any(t => t == null || string.IsNullOrWhiteSpace(t.id)) || (quests ?? Array.Empty<QuestProgress>()).Any(q => q == null || string.IsNullOrWhiteSpace(q.id) || q.stage < 0 || q.status == QuestStatus.Any || !Enum.IsDefined(typeof(QuestStatus), q.status)))
                throw new CommandException("트리거/퀘스트 변경 값이 유효하지 않습니다.");
            if ((withdrawEvidence ?? Array.Empty<string>()).Any(string.IsNullOrWhiteSpace) || (releaseReferences ?? Array.Empty<string>()).Any(name => !CommandParser.IsIdentifier(name)))
                throw new CommandException("회수할 증거 또는 삭제할 치환문의 이름이 유효하지 않습니다.");
        }
    }
    [Serializable] public sealed class PlayerAccessOverride { public string kind; public string member; public PlayerAccess access; }

    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, bool> triggers = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, QuestProgress> quests = new Dictionary<string, QuestProgress>(StringComparer.Ordinal);
        public bool GetTrigger(string id) => id != null && triggers.TryGetValue(id, out bool value) && value;
        public QuestProgress GetQuest(string id) => id != null && quests.TryGetValue(id, out QuestProgress state) ? state.Copy() : new QuestProgress { id = id, status = QuestStatus.NotStarted };
        public void SetTrigger(string id, bool value)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new CommandException("트리거 ID가 필요합니다.");
            if (triggers.TryGetValue(id, out bool previous) && previous == value) return;
            triggers[id] = value;
            if (id.StartsWith(KeepsakePrefix, StringComparison.Ordinal) || id.StartsWith(GivenPrefix, StringComparison.Ordinal)) ParcelRevision++;
            ActiveInspection?.RefreshFace();
            Revision++; NarrativeUpdated();
        }
        public void SetQuestStage(string id, int stage, QuestStatus status = QuestStatus.Active)
        {
            if (string.IsNullOrWhiteSpace(id) || stage < 0 || status == QuestStatus.Any || !Enum.IsDefined(typeof(QuestStatus), status)) throw new CommandException("퀘스트 상태가 유효하지 않습니다.");
            QuestProgress previous = GetQuest(id);
            if (previous.stage == stage && previous.status == status) return;
            quests[id] = new QuestProgress { id = id, stage = stage, status = status }; Revision++; NarrativeUpdated();
        }
        public void ApplyStoryEffects(StoryEffects effects)
        {
            if (effects == null) return;
            effects.Validate();
            foreach (TriggerValue trigger in effects.triggers ?? Array.Empty<TriggerValue>()) SetTrigger(trigger.id, trigger.value);
            foreach (QuestProgress quest in effects.quests ?? Array.Empty<QuestProgress>()) SetQuestStage(quest.id, quest.stage, quest.status);
            foreach (string id in effects.withdrawEvidence ?? Array.Empty<string>())
                if (evidence.Remove(id)) { Revision++; NarrativeUpdated(); }
            foreach (string name in effects.releaseReferences ?? Array.Empty<string>())
                if (Free(name)) NarrativeUpdated();
        }

        internal void ApplyReportEffects(StoryEffects effects)
        {
            if (!effects.HasChanges) return;
            ThreadAgent agent = string.IsNullOrEmpty(executingAgent) ? null : Agent(executingAgent);
            if (agent == null) ApplyStoryEffects(effects);
            else agent.ReportEffects.Add(effects.Copy());
        }
        private void RestoreStoryState(KernelSnapshot snapshot)
        {
            triggers.Clear(); quests.Clear();
            foreach (TriggerValue value in snapshot.triggers ?? Array.Empty<TriggerValue>()) triggers.Add(value.id, value.value);
            foreach (QuestProgress quest in snapshot.quests ?? Array.Empty<QuestProgress>())
            {
                new StoryEffects { quests = new[] { quest } }.Validate(); quests.Add(quest.id, quest.Copy());
            }
        }
    }

    public sealed partial class Entity
    {
        private readonly Dictionary<string, PlayerAccess> playerAccess = new Dictionary<string, PlayerAccess>(StringComparer.Ordinal);
        public void SetEntityAccess(PlayerAccess access) => SetPlayerAccess("entity", "", access);
        public void SetVariableAccess(string name, PlayerAccess access)
        {
            VariableDefinition field = GetVariableDefinition(name) ?? throw new CommandException("존재하지 않는 변수입니다: " + name);
            SetPlayerAccess("variable", field.Code, access);
        }
        public void SetFunctionAccess(string name, PlayerAccess access)
        {
            Operation function = AllOperations.FirstOrDefault(o => o.Matches(name)) ?? throw new CommandException("존재하지 않는 함수입니다: " + name);
            SetPlayerAccess("function", function.Code, access);
        }
        private void SetPlayerAccess(string kind, string member, PlayerAccess access)
        {
            if (!Enum.IsDefined(typeof(PlayerAccess), access)) throw new CommandException("공개 범위가 유효하지 않습니다.");
            string key = kind + ":" + member;
            bool changed = access == PlayerAccess.Inherit ? playerAccess.Remove(key) : !playerAccess.TryGetValue(key, out PlayerAccess old) || old != access;
            if (access != PlayerAccess.Inherit) playerAccess[key] = access;
            if (changed) ValueChanged?.Invoke();
        }
        internal bool Exposed(string kind, string member, IEnumerable<AccessRule> rules)
        {
            if (playerAccess.TryGetValue(kind + ":" + member, out PlayerAccess access)) return access != PlayerAccess.Internal;
            return rules.Select(r => r.PlayerAccess).LastOrDefault(a => a != PlayerAccess.Inherit) != PlayerAccess.Internal;
        }
        internal PlayerAccessOverride[] CapturePlayerAccess() => playerAccess.Select(p => new PlayerAccessOverride { kind = p.Key.Substring(0, p.Key.IndexOf(':')), member = p.Key.Substring(p.Key.IndexOf(':') + 1), access = p.Value }).ToArray();
        internal void RestorePlayerAccess(PlayerAccessOverride[] saved)
        {
            foreach (PlayerAccessOverride state in saved ?? Array.Empty<PlayerAccessOverride>())
                if (state.kind == "entity") SetEntityAccess(state.access);
                else if (state.kind == "variable") SetVariableAccess(state.member, state.access);
                else if (state.kind == "function") SetFunctionAccess(state.member, state.access);
                else throw new CommandException("저장된 공개 범위 대상이 유효하지 않습니다.");
        }
    }
}
