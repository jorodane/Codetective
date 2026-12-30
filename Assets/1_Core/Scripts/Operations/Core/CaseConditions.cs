using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum CaseCheckKind { Flag, Discovered, Evidence, Observation, Reference, WorldField, All, Any, MailRead, MailChoice, ReportPageSubmitted, MailReady, Exposure, Suspicion, ProgramRunning, AtHeadquarters, CarriedByThread }

    [Serializable]
    public sealed class CaseCheck
    {
        public CaseCheckKind kind;
        public string subject = "", field = "";
        public bool negate;
        public Datum expected = Datum.Empty;
        public string label = "";
        public int[] inputs = Array.Empty<int>();

        public CaseCheck Copy() => new CaseCheck
        {
            kind = kind, subject = subject, field = field, negate = negate, label = label,
            expected = (expected ?? Datum.Empty).Copy(), inputs = (inputs ?? Array.Empty<int>()).ToArray()
        };

        public string Description => string.IsNullOrWhiteSpace(label)
            ? (negate ? "아님 · " : "") + (kind == CaseCheckKind.All ? "모두 충족" : kind == CaseCheckKind.Any ? "하나 이상 충족" :
                kind + " · " + subject + (string.IsNullOrEmpty(field) ? "" : "." + field))
            : label;

        internal bool Matches(KernelRuntime runtime, bool[] prior)
        {
            bool matches;
            switch (kind)
            {
                case CaseCheckKind.Flag: matches = runtime.GetTrigger(subject); break;
                case CaseCheckKind.MailRead: matches = runtime.IsMailRead(subject); break;
                case CaseCheckKind.MailReady: matches = runtime.IsMailReady(subject); break;
                case CaseCheckKind.Exposure: matches = runtime.Exposure >= expected.number; break;
                case CaseCheckKind.CarriedByThread: matches = runtime.IsCarriedByThread(subject); break;
                case CaseCheckKind.AtHeadquarters: matches = runtime.IsInClinic(subject); break;
                case CaseCheckKind.ProgramRunning: matches = runtime.IsRunningProgram(subject, field); break;
                case CaseCheckKind.Suspicion: matches = runtime.Suspicion >= expected.number; break;
                case CaseCheckKind.MailChoice: matches = runtime.SelectedMailChoice(subject) == field; break;
                case CaseCheckKind.ReportPageSubmitted: matches = runtime.IsCaseReportPageSubmitted(subject, field); break;
                case CaseCheckKind.Discovered: matches = runtime.IsDiscovered(subject); break;
                case CaseCheckKind.Evidence: matches = runtime.HasCaseEvidence(subject); break;
                case CaseCheckKind.Observation: matches = runtime.HasCaseObservation(subject, field, expected); break;
                case CaseCheckKind.Reference: matches = runtime.Data.TryGetValue(subject, out DataSlot value) &&
                    value.value.kind != DataKind.Empty && runtime.IsPlayerVisible(value.value); break;
                case CaseCheckKind.WorldField:
                    Entity target = runtime.World.Find(subject);
                    matches = target?.GetVariableDefinition(field) != null && WorldRequirement.SameValue(target.GetValue(field), expected);
                    break;
                case CaseCheckKind.All: matches = inputs.All(i => prior[i]); break;
                case CaseCheckKind.Any: matches = inputs.Any(i => prior[i]); break;
                default: matches = false; break;
            }
            return negate ? !matches : matches;
        }
    }

    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, List<CaseOutcome>> caseOutcomes = new Dictionary<string, List<CaseOutcome>>(StringComparer.Ordinal);

        public bool HasCaseEvidence(string id) => !string.IsNullOrEmpty(id) && evidence.TryGetValue(id, out EvidenceRecord item) && IsPlayerVisible(item.value);

        internal bool HasCaseObservation(string id, string field, Datum expected)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (string.IsNullOrEmpty(field)) return observations.Any(o => o.subjectId == id && ObservationVisible(o));
            ObservationRecord latest = observations.Where(o => o.subjectId == id && o.field == field && ObservationVisible(o))
                .OrderByDescending(ObservationOrder).ThenByDescending(o => o.number).FirstOrDefault();
            return latest != null && (expected == null || expected.kind == DataKind.Empty || WorldRequirement.SameValue(latest.value, expected));
        }

        public string CaseCommandDenial(string targetId, string nodeId)
        {
            Entity target = Entity(targetId);
            if (target == null) return "명령 대상이 없습니다.";
            string denial = EntityDenial(target);
            if (denial != null) return denial;
            if (IsDayEnded) return "오늘의 업무 시간이 끝났습니다.";
            Operation action = target.EffectiveOperations.FirstOrDefault(operation => operation.StableHistoryId == nodeId ||
                operation.CaseBindings?.Any(binding => binding.caseCommandNodeId == nodeId) == true);
            if (action == null) return "현재 제공되지 않는 명령입니다.";
            denial = OperationDenial(target, action, null);
            if (denial != null || action.StableHistoryId == nodeId) return denial;
            return ActiveCaseBindings(action).Any(binding => binding.caseCommandNodeId == nodeId) ? null :
                "현재 상황에서 열려 있는 자료 조합이 아닙니다.";
        }

        public void RegisterCaseOutcome(string caseId, string outcomeId, int priority, StoryCondition condition, StoryEffects effects)
        {
            if (!CommandParser.IsIdentifier(caseId) || !CommandParser.IsIdentifier(outcomeId))
                throw new CommandException("케이스 결과 ID가 유효하지 않습니다.");
            condition.ValidateChecks();
            effects.Validate();
            if (!caseOutcomes.TryGetValue(caseId, out List<CaseOutcome> outcomes))
                caseOutcomes.Add(caseId, outcomes = new List<CaseOutcome>());
            if (outcomes.Any(o => o.id == outcomeId)) throw new CommandException("케이스 결과가 중복됩니다: " + outcomeId);
            outcomes.Add(new CaseOutcome { id = outcomeId, priority = priority, condition = condition.Copy(), effects = effects.Copy() });
            outcomes.Sort((a, b) => a.priority == b.priority ? string.CompareOrdinal(a.id, b.id) : b.priority.CompareTo(a.priority));
        }

        public void CheckCaseOutcomes()
        {
            RefreshCaseReportAvailability();
            foreach (var entry in caseOutcomes)
            {
                if (caseReports.ContainsKey(entry.Key) || GetTrigger("case." + entry.Key + ".resolved")) continue;
                ResolveCaseOutcome(entry.Key);
            }
            StampDeliveries();
            foreach (var definition in caseReports.Values)
                if (OwnsCaseDisk(definition) && !disks.ContainsKey(CaseDiskId(definition)) && MailAvailable(mail[definition.mailId]))
                    IssueCaseDisk(definition);
        }

        // Legacy outcome effects may accompany an accepted final report, but
        // cannot complete a report-driven case before submission.
        private bool ResolveCaseOutcome(string caseId)
        {
            if (!caseOutcomes.TryGetValue(caseId, out List<CaseOutcome> outcomes)) return false;
            CaseOutcome outcome = outcomes.FirstOrDefault(option => option.condition.Matches(this));
            if (outcome == null) return false;
            ApplyStoryEffects(outcome.effects);
            SetTrigger("case." + caseId + ".resolved", true);
            SetTrigger("case." + caseId + ".outcome." + outcome.id, true);
            return true;
        }

        private sealed class CaseOutcome
        {
            internal string id;
            internal int priority;
            internal StoryCondition condition;
            internal StoryEffects effects;
        }
    }
}
