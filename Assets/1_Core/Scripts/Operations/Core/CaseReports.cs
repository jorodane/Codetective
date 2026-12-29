using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    [Serializable] public sealed class CaseReportField
    {
        public string code = "";
        public bool matchValue;
        public Datum expected = Datum.Empty;

        public CaseReportField Copy() => new CaseReportField
        { code = code, matchValue = matchValue, expected = (expected ?? Datum.Empty).Copy() };

        // Empty/unknown observations never count. Zero and false are valid observations.
        // An explicitly expected empty collection can represent confirmed absence.
        public bool Accepts(Datum observed) => matchValue ?
            IsConfirmable(observed) && IsConfirmable(expected) && SameValue(observed, expected) : HasContent(observed);

        private static bool IsConfirmable(Datum value) => HasContent(value) ||
            (value != null && (value.kind == DataKind.Array || value.kind == DataKind.Dictionary) && value.Elements.Length == 0);

        private static bool SameValue(Datum observed, Datum expected)
        {
            if (observed.kind == DataKind.Text && expected.kind == DataKind.Text)
                return !string.IsNullOrEmpty(expected.textKey) ? observed.textKey == expected.textKey :
                    (string.IsNullOrEmpty(observed.text) ? observed.label : observed.text) ==
                    (string.IsNullOrEmpty(expected.text) ? expected.label : expected.text);
            if (observed.kind == expected.kind && (expected.kind == DataKind.Array || expected.kind == DataKind.Dictionary))
            {
                Datum[] actual = observed.Elements, required = expected.Elements;
                return actual.Length == required.Length && actual.Zip(required, SameValue).All(equal => equal);
            }
            return WorldRequirement.SameValue(observed, expected);
        }

        public static bool HasContent(Datum value)
        {
            if (value == null || value.kind == DataKind.Empty || value.kind == DataKind.Any) return false;
            if (value.kind == DataKind.Text) return !string.IsNullOrWhiteSpace(string.IsNullOrEmpty(value.text) ? value.label : value.text) ||
                !string.IsNullOrWhiteSpace(value.textKey);
            if (value.kind == DataKind.Number || value.kind == DataKind.Boolean) return true;
            if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
                return value.Elements.Length > 0 && value.Elements.All(HasContent);
            return !string.IsNullOrWhiteSpace(value.id);
        }
    }

    [Serializable] public sealed class CaseReportAnswer
    {
        public string entityId = "";
        public string acceptedTrigger = "", incompleteMessage = "";
        public bool requireAlias;
        public CaseReportField[] fields = Array.Empty<CaseReportField>();
        public CaseReportAnswer Copy() => new CaseReportAnswer
        { entityId = entityId, acceptedTrigger = acceptedTrigger, incompleteMessage = incompleteMessage, requireAlias = requireAlias,
            fields = fields?.Select(field => field?.Copy()).ToArray() };
    }

    [Serializable] public sealed class CaseReportCorrection
    {
        public string entityId = "", message = "";
        // A retired answer can preserve an already sealed receipt, never a draft or a new submission.
        public bool keepReceipt;
        public CaseReportCorrection Copy() => (CaseReportCorrection)MemberwiseClone();
    }

    [Serializable] public sealed class CaseReportSlot
    {
        public string id = "", label = "", labelKey = "";
        public CaseReportAnswer[] alternatives = Array.Empty<CaseReportAnswer>();
        public CaseReportCorrection[] corrections = Array.Empty<CaseReportCorrection>();
        public CaseReportSlot Copy() => new CaseReportSlot
        { id = id, label = label, labelKey = labelKey, alternatives = alternatives?.Select(answer => answer?.Copy()).ToArray(),
            corrections = corrections?.Select(item => item?.Copy()).ToArray() ?? Array.Empty<CaseReportCorrection>() };
    }

    [Serializable] public sealed class CaseReportQuestion
    {
        public string id = "", prompt = "", promptKey = "";
        public CaseReportSlot[] slots = Array.Empty<CaseReportSlot>();
        public CaseReportQuestion Copy() => new CaseReportQuestion
        { id = id, prompt = prompt, promptKey = promptKey, slots = slots?.Select(slot => slot?.Copy()).ToArray() };
    }

    [Serializable] public sealed class CaseReportPage
    {
        public string id = "", title = "", titleKey = "";
        public string lead = "", leadKey = "";
        public CaseReportQuestion[] questions = Array.Empty<CaseReportQuestion>();
        // Compiled from the checkpoint's incoming and outgoing graph wires.
        // Legacy pages have no extra condition or delivery.
        public StoryCondition start = new StoryCondition();
        public string[] discoveries = Array.Empty<string>();
        public ObservationDefinition[] reports = Array.Empty<ObservationDefinition>();
        public CaseReportPage Copy() => new CaseReportPage
        {
            id = id, title = title, titleKey = titleKey, lead = lead, leadKey = leadKey,
            questions = questions?.Select(question => question?.Copy()).ToArray(),
            start = start?.Copy() ?? new StoryCondition(), discoveries = (discoveries ?? Array.Empty<string>()).ToArray(),
            reports = (reports ?? Array.Empty<ObservationDefinition>()).Select(report => report?.Copy()).ToArray()
        };
        internal IEnumerable<CaseReportSlot> Slots => questions.SelectMany(question => question.slots);
    }

    public sealed class CaseReportDefinition
    {
        public string caseId, mailId, title;
        public string profileId, returnedCaseId;
        public int chapter;
        public bool showInIndex;
        public string[] objectIds = Array.Empty<string>();
        public StoryCondition start = new StoryCondition();
        public CaseReportPage[] pages = Array.Empty<CaseReportPage>();
        public StoryEffects onComplete = new StoryEffects();

        internal CaseReportDefinition Copy() => new CaseReportDefinition
        {
            caseId = caseId, mailId = mailId, title = title, profileId = profileId, returnedCaseId = returnedCaseId, start = start.Copy(),
            chapter = chapter, showInIndex = showInIndex, objectIds = objectIds.ToArray(),
            pages = pages.Select(page => page.Copy()).ToArray(), onComplete = onComplete.Copy()
        };
    }

    [Serializable] public sealed class CaseReportSelection
    {
        public string slotId, entityId;
        public CaseReportSelection Copy() => (CaseReportSelection)MemberwiseClone();
    }

    [Serializable] public sealed class CaseReportReceipt
    {
        public string pageId;
        public CaseReportSelection[] answers = Array.Empty<CaseReportSelection>();
        public CaseReportReceipt Copy() => new CaseReportReceipt
        { pageId = pageId, answers = (answers ?? Array.Empty<CaseReportSelection>()).Select(answer => answer.Copy()).ToArray() };
    }

    [Serializable] public sealed class CaseReportProgress
    {
        public string caseId, draftPageId;
        public CaseReportReceipt[] submitted = Array.Empty<CaseReportReceipt>();
        public CaseReportSelection[] draft = Array.Empty<CaseReportSelection>();
        public CaseReportProgress Copy() => new CaseReportProgress
        {
            caseId = caseId, draftPageId = draftPageId, submitted = submitted.Select(receipt => receipt.Copy()).ToArray(),
            draft = draft.Select(answer => answer.Copy()).ToArray()
        };
    }

    // Player-facing views intentionally omit alternative answers, required fields and unopened questions.
    public sealed class CaseReportSlotView
    {
        public string id, label, selectedEntityId;
    }

    public sealed class CaseReportQuestionView
    {
        public string prompt;
        public CaseReportSlotView[] slots;
    }

    public sealed class CaseReportView
    {
        public string caseId, title, pageId, pageTitle, lead;
        public int pageNumber, pageCount;
        public bool completed, waiting, personal, additional;
        public bool IsFinal => !personal && !waiting && pageCount > 0 && pageNumber == pageCount;
        public CaseReportQuestionView[] questions = Array.Empty<CaseReportQuestionView>();
    }

    public sealed class CaseReportData
    {
        public string id, name, type;
        public bool inCase;
    }

    public sealed class CaseReportSubmission
    {
        public bool accepted, completed;
        public string feedback;
        public string[] rejectedSlots = Array.Empty<string>();
    }

    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, CaseReportDefinition> caseReports = new Dictionary<string, CaseReportDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, CaseReportProgress> caseReportProgress = new Dictionary<string, CaseReportProgress>(StringComparer.Ordinal);

        public void RegisterCaseReport(CaseReportDefinition definition)
        {
            if (definition == null || !CommandParser.IsIdentifier(definition.caseId) ||
                string.IsNullOrEmpty(definition.mailId) || !mail.ContainsKey(definition.mailId) ||
                definition.pages == null || definition.pages.Length == 0 ||
                caseReports.ContainsKey(definition.caseId) || caseReports.Values.Any(report => report.mailId == definition.mailId))
                throw new CommandException("조사 보고서의 케이스, 시작 메일 또는 페이지를 확인하세요.");
            (definition.start ??= new StoryCondition()).ValidateChecks();
            (definition.onComplete ??= new StoryEffects()).Validate();

            var pageIds = new HashSet<string>(StringComparer.Ordinal);
            var questionIds = new HashSet<string>(StringComparer.Ordinal);
            var slotIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (CaseReportPage page in definition.pages)
            {
                if (page == null || !CommandParser.IsIdentifier(page.id) || !pageIds.Add(page.id) ||
                    page.questions == null || page.questions.Length == 0)
                    throw new CommandException("보고서 페이지에는 고유 ID와 질문이 필요합니다.");
                (page.start ??= new StoryCondition()).ValidateChecks();
                foreach (string id in page.discoveries ?? Array.Empty<string>())
                    if (Entity(id) == null) throw new CommandException("보고서 승인 후 제공할 자료가 없습니다: " + id);
                foreach (ObservationDefinition report in page.reports ?? Array.Empty<ObservationDefinition>())
                    if (report == null || Entity(report.subjectId) == null ||
                        report.useCurrentField && Entity(report.subjectId).GetVariableDefinition(report.field) == null ||
                        !report.useCurrentField && (report.value == null || !ReportValueReferencesExist(report.value)))
                        throw new CommandException("보고서 승인 후 제공할 관측 정보가 유효하지 않습니다.");
                foreach (CaseReportQuestion question in page.questions)
                {
                    if (question == null || !CommandParser.IsIdentifier(question.id) || !questionIds.Add(question.id) ||
                        (string.IsNullOrWhiteSpace(question.prompt) && string.IsNullOrWhiteSpace(question.promptKey)) ||
                        question.slots == null || question.slots.Length == 0)
                        throw new CommandException("보고서 질문에는 고유 ID, 질문 문구와 제출칸이 필요합니다.");
                    foreach (CaseReportSlot slot in question.slots)
                    {
                        if (slot == null || !CommandParser.IsIdentifier(slot.id) || !slotIds.Add(slot.id) ||
                            slot.alternatives == null || slot.alternatives.Length == 0)
                            throw new CommandException("보고서 제출칸에는 인정할 자료가 하나 이상 필요합니다: " + question.prompt);
                        var rejectedIds = new HashSet<string>(StringComparer.Ordinal);
                        foreach (CaseReportCorrection item in slot.corrections ?? Array.Empty<CaseReportCorrection>())
                            if (item == null || string.IsNullOrWhiteSpace(item.message) || Entity(item.entityId) == null ||
                                !rejectedIds.Add(item.entityId) || slot.alternatives.Any(answer => answer?.entityId == item.entityId))
                                throw new CommandException("반려할 자료와 사유를 확인하세요. " + question.prompt);
                        foreach (CaseReportAnswer answer in slot.alternatives)
                        {
                            Entity entity = Entity(answer?.entityId);
                            if (entity == null || answer.fields == null)
                                throw new CommandException("보고서에서 인정할 자료가 없습니다: " + question.prompt);
                            var fields = new HashSet<string>(StringComparer.Ordinal);
                            foreach (CaseReportField required in answer.fields)
                            {
                                VariableDefinition field = entity.GetVariableDefinition(required?.code);
                                if (field == null || field.Access?.PlayerAccess == PlayerAccess.Internal || !fields.Add(field.Code) ||
                                    required.matchValue && (!required.Accepts(required.expected) ||
                                        !ReportValueReferencesExist(required.expected) ||
                                        !Schemas.Accepts(field.Kind, field.SchemaId, required.expected, Entity)))
                                    throw new CommandException("보고서의 필수 속성 또는 인정 값이 잘못되었습니다: " + entity.Id + "." + required?.code);
                            }
                        }
                    }
                }
            }
            caseReports.Add(definition.caseId, definition.Copy());
        }

        // Derive this condition from sealed receipts, never an independently
        // mutable trigger that could become stale when loading an edited case.
        public bool IsCaseReportPageSubmitted(string caseId, string pageId) =>
            !string.IsNullOrEmpty(caseId) && !string.IsNullOrEmpty(pageId) &&
            caseReportProgress.TryGetValue(caseId, out CaseReportProgress progress) &&
            progress.submitted.Any(receipt => receipt.pageId == pageId);

        private bool ReportAvailable(CaseReportDefinition definition) => caseReportProgress.ContainsKey(definition.caseId) ||
            (IsMailRead(definition.mailId) && definition.start.Matches(this));

        private CaseReportProgress StartReport(CaseReportDefinition definition)
        {
            if (!caseReportProgress.TryGetValue(definition.caseId, out CaseReportProgress progress))
            {
                progress = new CaseReportProgress { caseId = definition.caseId, draftPageId = definition.pages[0].id };
                caseReportProgress.Add(definition.caseId, progress);
                if (OwnsCaseDisk(definition)) IssueCaseDisk(definition);
                Revision++;
            }
            return progress;
        }

        private void RefreshCaseReportAvailability()
        {
            foreach (CaseReportDefinition definition in caseReports.Values)
                if (ReportAvailable(definition)) StartReport(definition);
        }

        public CaseReportView ReportForMail(string mailId)
        {
            CaseReportDefinition definition = caseReports.Values.FirstOrDefault(report => report.mailId == mailId);
            return definition == null ? null : GetCaseReport(definition.caseId);
        }

        public event Action<string, string, int> ReportEvaluated;

        public string ProfileReportMail(string profileId) => string.IsNullOrEmpty(profileId) ? null :
            caseReports.Values.FirstOrDefault(report => report.profileId == profileId &&
                mail.TryGetValue(report.mailId, out StoryMail message) && MailAvailable(message))?.mailId;

        // A parallel personal form should not take over timing for the main investigation.
        public (string Case, string Page) CurrentInvestigation()
        {
            foreach (CaseReportDefinition definition in caseReports.Values.OrderBy(d => !string.IsNullOrEmpty(d.profileId)))
            {
                if (!caseReportProgress.TryGetValue(definition.caseId, out CaseReportProgress progress) ||
                    progress.submitted.Length >= definition.pages.Length) continue;
                return (definition.caseId, definition.pages[progress.submitted.Length].id);
            }
            return ("", "");
        }

        public CaseReportView GetCaseReport(string caseId)
        {
            if (string.IsNullOrEmpty(caseId) || !caseReports.TryGetValue(caseId, out CaseReportDefinition definition) ||
                !ReportAvailable(definition)) return null;
            caseReportProgress.TryGetValue(caseId, out CaseReportProgress progress);
            int index = progress?.submitted.Length ?? 0;
            var view = new CaseReportView
            {
                caseId = caseId, title = definition.title, pageCount = definition.pages.Length,
                personal = !string.IsNullOrEmpty(definition.profileId), additional = !string.IsNullOrEmpty(definition.returnedCaseId),
                pageNumber = Math.Min(index + 1, definition.pages.Length), completed = index >= definition.pages.Length
            };
            if (view.completed) return view;

            CaseReportPage page = definition.pages[index];
            if (!page.start.Matches(this))
            {
                view.waiting = true;
                if (index > 0)
                {
                    CaseReportPage receipt = definition.pages[index - 1];
                    view.lead = Text(receipt.leadKey, receipt.lead);
                }
                return view; // Do not expose this checkpoint's questions or title yet.
            }
            view.pageId = page.id;
            view.pageTitle = Text(page.titleKey, page.title);
            CaseReportSelection[] draft = progress?.draft ?? Array.Empty<CaseReportSelection>();
            view.questions = page.questions.Select(question => new CaseReportQuestionView
            {
                prompt = Text(question.promptKey, question.prompt),
                slots = question.slots.Select(slot => new CaseReportSlotView
                {
                    id = slot.id, label = Text(slot.labelKey, slot.label),
                    selectedEntityId = draft.FirstOrDefault(answer => answer.slotId == slot.id)?.entityId ?? ""
                }).ToArray()
            }).ToArray();
            return view;
        }

        // Only return sealed answers. Details reflect what the player currently knows.
        public IEnumerable<(string Page, string Question, string Answer, string Details)> ReviewedAnswers(string caseId)
        {
            if (!caseReportProgress.TryGetValue(caseId, out CaseReportProgress progress)) yield break;
            CaseReportDefinition definition = caseReports[caseId];
            for (int i = 0; i < progress.submitted.Length; ++i)
            {
                CaseReportPage page = definition.pages[i];
                foreach (CaseReportQuestion question in page.questions)
                foreach (CaseReportSlot slot in question.slots)
                {
                    string id = progress.submitted[i].answers.First(selection => selection.slotId == slot.id).entityId;
                    bool visible = IsDiscovered(id) && CanLinkObject(id);
                    string prompt = Text(question.promptKey, question.prompt);
                    string label = Text(slot.labelKey, slot.label);
                    if (question.slots.Length > 1 && !string.IsNullOrWhiteSpace(label)) prompt += "  ·  " + label;
                    yield return (Text(page.titleKey, page.title), prompt,
                        visible ? KnownName(id) : "—", visible ? KnownSummary(id) : "");
                }
            }
        }

        public CaseReportData[] CaseReportDataOptions(string caseId)
        {
            CaseReportView view = GetCaseReport(caseId);
            if (view == null || view.completed || view.waiting) return Array.Empty<CaseReportData>();
            var local = new HashSet<string>(caseReports[caseId].objectIds, StringComparer.Ordinal);
            return discoveries.Keys.Where(CanLinkObject).Select(id =>
            {
                Entity entity = Entity(id);
                return new CaseReportData
                {
                    id = id, name = KnownName(id, DisplayLanguage == "en" ? "Unknown data" : "미확인 자료"),
                    type = Text(entity.Schema.LabelKey, entity.Schema.NameFor(Language)), inCase = local.Contains(id)
                };
            }).OrderByDescending(item => item.inCase).ThenBy(item => item.name, StringComparer.Ordinal)
                .ThenBy(item => item.id, StringComparer.Ordinal).ToArray();
        }

        public bool SetCaseReportAnswer(string caseId, string pageId, string slotId, string entityId)
        {
            CaseReportView view = GetCaseReport(caseId);
            if (view == null || view.completed || view.waiting || view.pageId != pageId ||
                !view.questions.SelectMany(question => question.slots).Any(slot => slot.id == slotId) ||
                (!string.IsNullOrEmpty(entityId) && (!IsDiscovered(entityId) || !CanLinkObject(entityId)))) return false;
            CaseReportProgress progress = StartReport(caseReports[caseId]);
            string previous = progress.draft.FirstOrDefault(answer => answer.slotId == slotId)?.entityId ?? "";
            if (previous == (entityId ?? "")) return true;
            var draft = progress.draft.Where(answer => answer.slotId != slotId).ToList();
            if (!string.IsNullOrEmpty(entityId)) draft.Add(new CaseReportSelection { slotId = slotId, entityId = entityId });
            progress.draftPageId = pageId;
            progress.draft = draft.ToArray();
            Revision++; NarrativeUpdated();
            return true;
        }

        public CaseReportSubmission SubmitCaseReportPage(string caseId, string pageId)
        {
            CaseReportView view = GetCaseReport(caseId);
            if (view == null || view.completed || view.waiting || view.pageId != pageId)
                return new CaseReportSubmission();
            CaseReportDefinition definition = caseReports[caseId];
            CaseReportProgress progress = StartReport(definition);
            CaseReportPage page = definition.pages[progress.submitted.Length];
            var chosen = new List<CaseReportAnswer>();
            string feedback = null;
            var rejected = new List<string>();
            foreach (var slot in page.Slots)
            {
                string selected = progress.draft.FirstOrDefault(answer => answer.slotId == slot.id)?.entityId;
                if (string.IsNullOrEmpty(selected) || !IsDiscovered(selected) || !CanLinkObject(selected))
                {
                    rejected.Add(slot.id);
                    continue;
                }
                CaseReportAnswer match = slot.alternatives.FirstOrDefault(answer => answer.entityId == selected &&
                    (!answer.requireAlias || data.Values.Any(entry => entry.value.CanReferenceEntity && entry.value.id == selected)) &&
                    answer.fields.All(required => ReportFieldObserved(selected, required)));
                if (match != null) { chosen.Add(match); continue; }
                rejected.Add(slot.id);
                if (string.IsNullOrEmpty(feedback))
                    feedback = slot.alternatives.FirstOrDefault(answer => answer.entityId == selected)?.incompleteMessage ??
                        slot.corrections.FirstOrDefault(item => item.entityId == selected)?.message;
            }
            if (rejected.Count > 0)
            {
                ReportEvaluated?.Invoke(caseId, pageId, rejected.Count);
                return new CaseReportSubmission { rejectedSlots = rejected.ToArray(), feedback = feedback };
            }

            // Accept and seal the current page. Subsequent pages cannot be opened early or
            // retroactively change this receipt if the world or a witness's account changes.
            progress.submitted = progress.submitted.Append(new CaseReportReceipt
            { pageId = page.id, answers = progress.draft.Select(answer => answer.Copy()).ToArray() }).ToArray();
            progress.draft = Array.Empty<CaseReportSelection>();
            bool completed = progress.submitted.Length == definition.pages.Length;
            progress.draftPageId = completed ? "" : definition.pages[progress.submitted.Length].id;
            string source = "보고서 / " + Text(page.titleKey, page.title);
            foreach (CaseReportAnswer answer in chosen)
                if (!string.IsNullOrWhiteSpace(answer.acceptedTrigger)) SetTrigger(answer.acceptedTrigger, true);
            foreach (string id in page.discoveries) Discover(id, source);
            foreach (ObservationDefinition report in page.reports) Observe(report);
            if (completed)
            {
                ApplyStoryEffects(definition.onComplete);
                ResolveCaseOutcome(caseId);
                SetTrigger("case." + caseId + ".resolved", true);
            }
            CheckCaseOutcomes();
            Revision++; NarrativeUpdated();
            ReportEvaluated?.Invoke(caseId, pageId, 0);
            return new CaseReportSubmission { accepted = true, completed = completed };
        }

        private bool ReportValueReferencesExist(Datum value)
        {
            if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
                return value.Elements.All(ReportValueReferencesExist);
            return !value.CanReferenceEntity || Entity(value.id) != null;
        }

        private bool ReportFieldObserved(string entityId, CaseReportField requirement)
        {
            try
            {
                VariableDefinition field = Entity(entityId)?.GetVariableDefinition(requirement.code);
                Datum observed = LastKnownValue(entityId, requirement.code);
                return field != null && requirement.Accepts(observed) && ReportValueReferencesExist(observed) &&
                    Schemas.Accepts(field.Kind, field.SchemaId, observed, Entity);
            }
            catch (CommandException) { return false; }
        }

        private static bool RecognizesReceipt(CaseReportSlot slot, string id) =>
            slot.alternatives.Any(answer => answer.entityId == id) ||
            slot.corrections.Any(correction => correction.keepReceipt && correction.entityId == id);

        private void RestoreCaseReports(KernelSnapshot snapshot)
        {
            caseReportProgress.Clear();
            foreach (CaseReportProgress saved in snapshot.caseReports ?? Array.Empty<CaseReportProgress>())
            {
                if (saved == null || string.IsNullOrEmpty(saved.caseId) || !caseReports.TryGetValue(saved.caseId, out CaseReportDefinition definition) ||
                    caseReportProgress.ContainsKey(saved.caseId)) continue;
                // Preserve the accepted prefix across case edits, but never skip a new/reordered page.
                var receipts = new List<CaseReportReceipt>();
                foreach (CaseReportReceipt receipt in saved.submitted ?? Array.Empty<CaseReportReceipt>())
                {
                    if (receipt == null || receipts.Count >= definition.pages.Length) break;
                    CaseReportPage page = definition.pages[receipts.Count];
                    if (receipt.pageId != page.id || receipt.answers == null ||
                        receipt.answers.Length != page.Slots.Count() || receipt.answers.Any(answer => answer == null) ||
                        !page.Slots.All(slot => receipt.answers.Any(answer => answer.slotId == slot.id &&
                            RecognizesReceipt(slot, answer.entityId)))) break;
                    receipts.Add(receipt.Copy());
                }
                var progress = new CaseReportProgress { caseId = saved.caseId, submitted = receipts.ToArray(), draftPageId = "" };
                if (receipts.Count < definition.pages.Length)
                {
                    CaseReportPage page = definition.pages[receipts.Count];
                    progress.draftPageId = page.id;
                    if (saved.draftPageId == page.id)
                        progress.draft = (saved.draft ?? Array.Empty<CaseReportSelection>()).Where(answer =>
                            answer != null && page.Slots.Any(slot => slot.id == answer.slotId) && Entity(answer.entityId) != null)
                            .GroupBy(answer => answer.slotId, StringComparer.Ordinal).Select(group => group.Last().Copy()).ToArray();
                }
                caseReportProgress.Add(saved.caseId, progress);
            }
            foreach (CaseReportDefinition definition in caseReports.Values)
            {
                // A legacy outcome or an incomplete report in an older save must not signify completion.
                string flag = "case." + definition.caseId + ".resolved";
                triggers[flag] = caseReportProgress.TryGetValue(definition.caseId, out CaseReportProgress progress) &&
                    progress.submitted.Length == definition.pages.Length;
            }
        }
    }
}
