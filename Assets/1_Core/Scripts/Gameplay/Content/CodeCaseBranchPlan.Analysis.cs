using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public enum CaseUsageKind { Acquisition, Use, Report, Reference }

    public sealed class CaseObjectUsage
    {
        public CaseUsageKind kind;
        public string nodeId, objectId, detail;
        public bool reachable;
    }

    public sealed class CasePageCheck
    {
        public string nodeId, title;
        public bool before, after;
        public string[] blockers;
    }

    public sealed class CaseRouteCheck
    {
        public CasePageCheck[] pages;
        public bool truncated;
    }

    public sealed partial class CodeCaseBranchPlan
    {
        // Typed references only. A word in the story that happens to match an ID is not a dependency.
        public IEnumerable<CaseObjectUsage> ObjectUsages(string id)
        {
            if (string.IsNullOrEmpty(id)) yield break;
            bool found = false;
            var translatedKeys = new HashSet<string>((document.translations ?? Array.Empty<TextTranslation>())
                .Where(row => row != null && ObjectReferenceText.Parse(row.text).Spans.Any(span => span.Id == id))
                .Select(row => row.key), StringComparer.Ordinal);
            var visitor = new CaseGraphReferences(value => { found |= value == id; return value; },
                key => { found |= translatedKeys.Contains(key); return key; });
            var signals = new HashSet<string>((document.objects.Find(o => o?.id == id)?.map?.sounds ?? Array.Empty<FieldSoundCue>())
                .Where(cue => !string.IsNullOrEmpty(cue?.pinTrigger)).Select(cue => cue.pinTrigger), StringComparer.Ordinal);
            if (initial.Contains(id))
                yield return new CaseObjectUsage { kind = CaseUsageKind.Acquisition, detail = "초기 정보", reachable = true };
            foreach (CaseNode node in nodes.Values)
            {
                CaseObjectUsage At(CaseUsageKind kind, string detail) => new CaseObjectUsage
                    { kind = kind, nodeId = node.id, detail = detail, reachable = IsReachable(node) };

                bool info = node.kind == CaseNodeKind.Information && InformationObjects(node).Contains(id);
                bool delivers = info || DiscoveriesFrom(node).Contains(id);
                if (delivers)
                {
                    string detail = info ? (node.informationId == id ? "정보 획득" : "속성에서 발견") :
                        node.kind == CaseNodeKind.Conversation ? "대화 완료" :
                        MentionedObjects(node).Contains(id) ? "본문 단서" : "전달";
                    if (info && node.informationId == id)
                    {
                        string[] fields = SelectedInformationFields(node).Select(f => f.LabelFor(CommandLocale.Korean)).ToArray();
                        if (fields.Length > 0) detail += " · " + string.Join(", ", fields);
                    }
                    yield return At(CaseUsageKind.Acquisition, detail);
                }
                if (node.kind == CaseNodeKind.Report)
                {
                    string[] slots = ReportUses(node.reportPage, id).ToArray();
                    foreach (string slot in slots) yield return At(CaseUsageKind.Report, slot);
                    if (slots.Length > 0) continue;
                }
                if (node.kind == CaseNodeKind.Condition && node.condition?.kind == CaseCheckKind.Flag && signals.Contains(node.condition.subject))
                    yield return At(CaseUsageKind.Use, "현장음 채록 조건");
                found = false;
                visitor.Visit(node);
                if (!found || info || delivers && node.kind != CaseNodeKind.Conversation) continue;
                string role = node.kind == CaseNodeKind.Command ?
                    (node.command.targetId == id ? "명령 대상" : "매개변수") :
                    node.kind == CaseNodeKind.Condition ? "조건" : node.kind == CaseNodeKind.Conversation ? "연결 대상" : "참조";
                yield return At(CaseUsageKind.Use, role);
            }
            foreach (CaseReportPage page in document.report?.pages ?? Array.Empty<CaseReportPage>())
                foreach (string slot in ReportUses(page, id))
                    yield return new CaseObjectUsage { kind = CaseUsageKind.Report, detail = Text(page.titleKey, page.title) + " · " + slot, reachable = true };
            foreach (CaseObject other in document.objects)
            {
                if (other == null || other.id == id) continue;
                found = false;
                visitor.Visit(other);
                if (found) yield return new CaseObjectUsage { kind = CaseUsageKind.Reference, objectId = other.id, detail = Label(other.id), reachable = true };
            }
        }

        private IEnumerable<string> ReportUses(CaseReportPage page, string id)
        {
            string FieldName(CaseReportField field) => field == null ? "" :
                InformationFields(id).FirstOrDefault(def => def.Matches(field.code))?.LabelFor(CommandLocale.Korean) ?? field.code;
            foreach (var question in page?.questions ?? Array.Empty<CaseReportQuestion>())
                foreach (var slot in question?.slots ?? Array.Empty<CaseReportSlot>())
                {
                    if (slot == null) continue;
                    string label = Text(question.promptKey, question.prompt) + " / " + Text(slot.labelKey, slot.label);
                    foreach (var answer in slot.alternatives ?? Array.Empty<CaseReportAnswer>())
                    {
                        if (answer == null) continue;
                        var fields = answer.fields ?? Array.Empty<CaseReportField>();
                        if (answer.entityId == id)
                            yield return label + (fields.Length == 0 ? "" : " · " + string.Join(", ", fields.Select(FieldName)));
                        else if (fields.Any(f => f?.matchValue == true && ReferenceIds(f.expected).Contains(id)))
                            yield return label + " · 필수 속성값";
                    }
                    if (slot.corrections?.Any(c => c?.entityId == id) == true) yield return label + " · 정정 대상";
                }
        }

        public bool CanExcludeAction(CaseNode node) => node?.kind == CaseNodeKind.Command || node?.kind == CaseNodeKind.Response ||
            node?.kind == CaseNodeKind.Condition && node.condition?.kind == CaseCheckKind.Flag && !node.condition.negate &&
            !string.IsNullOrEmpty(node.condition.subject) && document.objects.Any(item =>
                item?.map?.sounds?.Any(cue => cue?.pinTrigger == node.condition.subject) == true);

        // Exclude the execution, never its prerequisite wires. Deleting wires would
        // accidentally make downstream responses unconditional.
        public CaseRouteCheck CheckWithoutActions(IEnumerable<string> actionIds)
        {
            var excluded = new HashSet<string>(actionIds, StringComparer.Ordinal);
            if (excluded.Count == 0 || excluded.Any(id => id == null || !nodes.TryGetValue(id, out var node) || !CanExcludeAction(node)))
                throw new CommandException("제외할 명령, 응답 또는 채록 조건을 선택하세요.");
            var alternative = new CodeCaseBranchPlan(document, catalog, excluded);
            var pages = new List<CasePageCheck>();
            foreach (CaseNode checkpoint in CodeCaseReportGraph.OrderedNodes(document))
            {
                var page = checkpoint.reportPage;
                var routes = alternative.Routes(checkpoint).ToArray();
                bool after = routes.Any(route => alternative.PageCoveredIn(route, page));
                pages.Add(new CasePageCheck
                {
                    nodeId = checkpoint.id, title = checkpoint.reportOrder + " · " + checkpoint.DisplayName,
                    before = Routes(checkpoint).Any(route => PageCoveredIn(route, page)), after = after,
                    blockers = after ? Array.Empty<string>() : alternative.Blockers(checkpoint, routes.Length > 0).ToArray()
                });
            }
            if (pages.Count == 0 && document.HasReport)
            {
                // Legacy forms must satisfy all pages on the same path.
                var warnings = alternative.ReportWarnings();
                pages.Add(new CasePageCheck { title = "기존 보고서", before = ReportWarnings().Count == 0,
                    after = warnings.Count == 0, blockers = warnings.ToArray() });
            }
            return new CaseRouteCheck { pages = pages.ToArray(), truncated = truncatedDialoguePaths || alternative.truncatedDialoguePaths };
        }
    }
}
