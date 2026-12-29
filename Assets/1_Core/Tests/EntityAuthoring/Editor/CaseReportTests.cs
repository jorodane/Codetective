using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests
{
    public sealed class CaseReportTests
    {
        private const string CaseId = "reportCase";
        private static string MailId => CodeCaseCompiler.MailId(CaseId);

        private static CodeCaseDocument Draft()
        {
            var document = new CodeCaseDocument { id = CaseId, title = "Report case" };
            document.objects.Add(new CaseObject { id = "interviewee", schema = "Person", label = "Witness",
                fields = new[] { new CaseField { code = "age", value = Datum.Number(0) } } });
            document.objects.Add(new CaseObject { id = "recordA", schema = "Document", label = "Record A",
                fields = new[] { new CaseField { code = "description", value = Datum.Text("Confirmed") } } });
            document.objects.Add(new CaseObject { id = "recordB", schema = "Document", label = "Record B",
                fields = new[] { new CaseField { code = "description", value = Datum.Text("Alternate") } } });
            document.objects.Add(new CaseObject { id = "decoy", schema = "Document", label = "Decoy",
                fields = new[] { new CaseField { code = "description", value = Datum.Text("Confirmed") } } });
            document.objects.Add(new CaseObject { id = "sealedObject", schema = "Keyword", label = "Unseen",
                fields = new[] { new CaseField { code = "description", value = Datum.Text("Origin") } } });
            Node(document, "mail", CaseNodeKind.Mail);
            Node(document, "proceed", CaseNodeKind.MailChoice);
            Node(document, "decline", CaseNodeKind.MailChoice);
            Wire(document, "mail", "proceed");
            Wire(document, "mail", "decline");
            Reveal(document, "witnessIdentity", "mail", "interviewee");
            Reveal(document, "recordIdentity", "mail", "recordA");
            Reveal(document, "alternativeIdentity", "mail", "recordB");
            Reveal(document, "wrongEvidence", "mail", "decoy", "description");
            Reveal(document, "witnessAge", "proceed", "interviewee", "age");
            var command = Node(document, "inspect", CaseNodeKind.Command);
            command.command = new CaseCommand { targetId = "interviewee", templateKey = "look()" };
            Wire(document, "witnessAge", "inspect");
            Node(document, "inspected", CaseNodeKind.Response);
            Wire(document, "inspect", "inspected");
            Reveal(document, "recordContent", "inspected", "recordA", "description");
            Reveal(document, "finalInformation", "inspected", "sealedObject", "description");
            var outcome = Node(document, "legacyEnd", CaseNodeKind.Outcome);
            outcome.outcome.triggers = new[] { new TriggerValue { id = "legacy.outcome", value = true } };
            Wire(document, "witnessAge", outcome.id);
            document.report = new CaseReportForm
            {
                startNodeId = "proceed",
                pages = new[]
                {
                    new CaseReportPage { id = "pageOne", title = "Initial report", questions = new[]
                    {
                        new CaseReportQuestion { id = "questionOne", prompt = "Who and which record?", slots = new[]
                        {
                            Slot("witnessSlot", Answer("interviewee", Field("age"))),
                            Slot("recordSlot", Answer("recordA", Field("description", Datum.Text("Confirmed"))),
                                Answer("recordB", Field("description")))
                        } }
                    } },
                    new CaseReportPage { id = "pageTwo", title = "Secret follow-up", questions = new[]
                    {
                        new CaseReportQuestion { id = "questionTwo", prompt = "Hidden question", promptKey = "report.question.final", slots = new[]
                        { Slot("finalSlot", Answer("sealedObject", Field("description"))) } }
                    } }
                },
                onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "next.case.ready", value = true } } }
            };
            document.translations = new[]
            {
                new TextTranslation { key = "report.question.final", language = "en", text = "Final English question" },
                new TextTranslation { key = "report.question.final", language = "ko", text = "마지막 질문" }
            };
            return document;
        }

        private static CaseNode Node(CodeCaseDocument document, string id, CaseNodeKind kind)
        {
            var node = new CaseNode { id = id, kind = kind, title = id };
            document.nodes.Add(node);
            return node;
        }

        private static void Wire(CodeCaseDocument document, string from, string to) =>
            document.links.Add(new CaseLink { from = from, to = to });

        private static CaseNode Reveal(CodeCaseDocument document, string id, string from, string target, params string[] fields)
        {
            var node = Node(document, id, CaseNodeKind.Information);
            node.informationId = target;
            node.informationFields = fields;
            Wire(document, from, id);
            return node;
        }

        private static CaseReportSlot Slot(string id, params CaseReportAnswer[] answers) =>
            new CaseReportSlot { id = id, alternatives = answers };

        private static CaseReportAnswer Answer(string entityId, params CaseReportField[] fields) =>
            new CaseReportAnswer { entityId = entityId, fields = fields };

        private static CaseReportField Field(string code, Datum expected = null) =>
            new CaseReportField { code = code, matchValue = expected != null, expected = expected ?? Datum.Empty };

        private static KernelRuntime Play(CodeCaseDocument document)
        {
            var runtime = ClinicScenario.Create();
            CodeCaseCompiler.Install(runtime, new[] { document });
            return runtime;
        }

        private static void Start(KernelRuntime runtime)
        {
            runtime.ReadMail(MailId);
            runtime.ChooseMail(MailId, "proceed");
        }

        private static void Set(KernelRuntime runtime, string page, string slot, string entity) =>
            Assert.That(runtime.SetCaseReportAnswer(CaseId, page, slot, entity), Is.True);

        private static void Observe(KernelRuntime runtime, string id, string field, Datum value) =>
            runtime.Observe(new ObservationDefinition { subjectId = id, field = field, value = value });

        [Test]
        public void ReportMaterialPreviewsOnlyUseCurrentObservationsAndKeepAlternativesVisible()
        {
            KernelRuntime runtime = Play(Draft());
            Start(runtime);
            var records = runtime.CaseReportDataOptions(CaseId);
            Assert.That(records.Single(row => row.id == "recordB").inCase, Is.True);
            Assert.That(records.Single(row => row.id == "decoy").inCase, Is.True);
            Assert.That(runtime.KnownSummary("recordB"), Is.Empty);
            Assert.That(runtime.KnownSummary("sealedObject"), Is.Empty);
            Assert.That(runtime.KnownSummary("decoy"), Is.EqualTo("Confirmed"));
            Observe(runtime, "recordB", "description", Datum.Text("Copy received by fax"));
            Assert.That(runtime.KnownSummary("recordB"), Is.EqualTo("Copy received by fax"));
        }

        [Test]
        public void TheReportOpensAtTheChosenInvestigationStartAndNeverRevealsUnopenedPages()
        {
            KernelRuntime runtime = Play(Draft());
            Assert.That(runtime.ReportForMail(MailId), Is.Null);
            runtime.ReadMail(MailId);
            Assert.That(runtime.ReportForMail(MailId), Is.Null);
            runtime.ChooseMail(MailId, "proceed");
            CaseReportView report = runtime.ReportForMail(MailId);
            Assert.That(report.pageNumber, Is.EqualTo(1));
            Assert.That(report.questions.Single().prompt, Is.EqualTo("Who and which record?"));
            Assert.That(report.pageTitle, Is.EqualTo("Initial report"));
            Assert.That(runtime.CaseReportDataOptions(CaseId).Select(item => item.id), Does.Not.Contain("sealedObject"));
            Assert.That(runtime.SetCaseReportAnswer(CaseId, "pageTwo", "finalSlot", "sealedObject"), Is.False);
            Assert.That(runtime.SetCaseReportAnswer(CaseId, "pageOne", "recordSlot", "sealedObject"), Is.False);
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageTwo").accepted, Is.False);
            Assert.That(runtime.GetTrigger("case." + CaseId + ".resolved"), Is.False);
            Assert.That(runtime.GetTrigger("legacy.outcome"), Is.False);

            KernelRuntime declined = Play(Draft());
            declined.ReadMail(MailId);
            declined.ChooseMail(MailId, "decline");
            Assert.That(declined.GetCaseReport(CaseId), Is.Null);
        }

        [Test]
        public void ReturnNoticeFollowsTheOriginalFinalAndPreservesItsOwnDeliveryCheck()
        {
            CodeCaseDocument original = Draft();
            original.EntryMail.mail.chapter = 2;
            var supplement = new CodeCaseDocument { id = "returnNotice", title = "Review" };
            CaseMail notice = Node(supplement, "mail", CaseNodeKind.Mail).mail;
            notice.returnedCaseId = original.id;
            notice.chapter = 3;
            notice.condition.checks = new[] { new CaseCheck { kind = CaseCheckKind.Flag, subject = "review.ready" } };
            supplement.report.pages = new[] { original.report.pages.Last().Copy() };
            var batch = new[] { supplement, original };
            Assert.Throws<CommandException>(() => CodeCaseCompiler.Install(ClinicScenario.Create(), batch));
            notice.chapter = original.EntryMail.mail.chapter;
            var runtime = ClinicScenario.Create();
            CodeCaseCompiler.Install(runtime, batch);
            Assert.That(notice.condition.checks, Has.Length.EqualTo(1));
            string mail = CodeCaseCompiler.MailId(supplement.id);
            Start(runtime);
            runtime.SetTrigger("review.ready", true);
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.True);
            runtime.Tick(1);
            Set(runtime, "pageOne", "witnessSlot", "interviewee");
            Set(runtime, "pageOne", "recordSlot", "recordA");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.True);
            Assert.Throws<CommandException>(() => runtime.ReadMail(mail));
            runtime.SetTrigger("review.ready", false);
            Set(runtime, "pageTwo", "finalSlot", "sealedObject");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageTwo").completed, Is.True);
            Assert.Throws<CommandException>(() => runtime.ReadMail(mail));
            runtime.SetTrigger("review.ready", true);
            runtime.ReadMail(mail);
            Assert.That(runtime.ReportForMail(mail).title, Is.EqualTo(original.title));
            Assert.That(runtime.ReportForMail(mail).additional, Is.True);
            Assert.That(runtime.ReportForMail(mail).completed, Is.False);
            Assert.That(runtime.GetCaseReport(CaseId).completed, Is.True);
        }

        [Test]
        public void EverySlotRequiresAnAcceptedObjectAndItsActualObservedContents()
        {
            KernelRuntime runtime = Play(Draft());
            Start(runtime);
            // A numeric zero is a genuinely acquired field.
            Assert.That(runtime.LastKnownValue("interviewee", "age").kind, Is.EqualTo(DataKind.Number));
            Set(runtime, "pageOne", "witnessSlot", "interviewee");
            Set(runtime, "pageOne", "recordSlot", "recordA");
            // The world's document is complete, but the player has not read it.
            Assert.That(runtime.World.Find("recordA").GetValue("description").text, Is.EqualTo("Confirmed"));
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").rejectedSlots, Is.EqualTo(new[] { "recordSlot" }));
            Observe(runtime, "recordA", "description", Datum.Text("Disputed"));
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.False);
            // A different object with the same value is not an acceptable substitute.
            Set(runtime, "pageOne", "recordSlot", "decoy");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.False);
            Set(runtime, "pageOne", "recordSlot", "recordB");
            Observe(runtime, "recordB", "description", Datum.Text(" "));
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.False);
            Observe(runtime, "recordB", "description", Datum.Number(42));
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.False);
            Observe(runtime, "recordB", "description", Datum.Text("Alternate"));
            CaseReportSubmission result = runtime.SubmitCaseReportPage(CaseId, "pageOne");
            Assert.That(result.accepted, Is.True);
            Assert.That(result.completed, Is.False);
            Assert.That(runtime.GetCaseReport(CaseId).pageNumber, Is.EqualTo(2));
            runtime.DisplayLanguage = "en";
            Assert.That(runtime.GetCaseReport(CaseId).questions.Single().prompt, Is.EqualTo("Final English question"));
            Assert.That(runtime.GetTrigger("case." + CaseId + ".resolved"), Is.False);
        }

        [Test]
        public void PageReceiptsAndDraftsSurviveSaveAndOnlyTheFinalSubmissionCompletesTheCase()
        {
            CodeCaseDocument document = Draft();
            KernelRuntime runtime = Play(document);
            Start(runtime);
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.True);
            runtime.Tick(1);
            Set(runtime, "pageOne", "witnessSlot", "interviewee");
            Set(runtime, "pageOne", "recordSlot", "recordA");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.True);
            Set(runtime, "pageTwo", "finalSlot", "sealedObject");
            KernelSnapshot snapshot = JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(runtime.Capture()));
            KernelRuntime restored = Play(document);
            restored.Restore(snapshot);
            CaseReportView report = restored.GetCaseReport(CaseId);
            Assert.That(report.pageId, Is.EqualTo("pageTwo"));
            Assert.That(report.questions.Single().slots.Single().selectedEntityId, Is.EqualTo("sealedObject"));
            Assert.That(restored.GetTrigger("case." + CaseId + ".resolved"), Is.False);
            Assert.That(restored.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.False);
            Assert.That(restored.SubmitCaseReportPage(CaseId, "pageTwo").completed, Is.True);
            Assert.That(restored.GetTrigger("case." + CaseId + ".resolved"), Is.True);
            Assert.That(restored.GetTrigger("next.case.ready"), Is.True);
            Assert.That(restored.GetTrigger("legacy.outcome"), Is.True);
            Assert.That(restored.GetCaseReport(CaseId).questions, Is.Empty);
            Assert.That(restored.SubmitCaseReportPage(CaseId, "pageTwo").accepted, Is.False);
            runtime = Play(document);
            runtime.Restore(restored.Capture());
            Assert.That(runtime.GetCaseReport(CaseId).completed, Is.True);
            Assert.That(runtime.Capture().caseReports.Single().submitted.Length, Is.EqualTo(2));
        }

        [Test]
        public void RetiringEvidenceCanPreserveOnlyPreviouslyApprovedAnswers()
        {
            var original = Play(Draft());
            Start(original);
            Assert.That(original.Execute("interviewee.look()").Success, Is.True);
            original.Tick(1);
            Set(original, "pageOne", "witnessSlot", "interviewee");
            Set(original, "pageOne", "recordSlot", "recordA");
            var draft = original.Capture();
            Assert.That(original.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.True);
            var accepted = original.Capture();

            var current = Draft();
            var slot = current.report.pages[0].questions[0].slots[1];
            slot.alternatives = new[] { Answer("recordB", Field("description")) };
            slot.corrections = new[] { new CaseReportCorrection
                { entityId = "recordA", message = "The original is required.", keepReceipt = true } };
            var updated = Play(CodeCaseAsset.Read(JsonUtility.ToJson(current)));
            updated.Restore(draft);
            var rejected = updated.SubmitCaseReportPage(CaseId, "pageOne");
            Assert.That(rejected.accepted, Is.False);
            Assert.That(rejected.feedback, Is.EqualTo("The original is required."));
            updated.Restore(accepted);
            Assert.That(updated.GetCaseReport(CaseId).pageId, Is.EqualTo("pageTwo"));
            Assert.That(updated.ReviewedAnswers(CaseId).Last().Answer, Is.EqualTo(updated.KnownName("recordA")));
            Assert.That(updated.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.False);

            slot.corrections[0].keepReceipt = false;
            var strict = Play(current);
            strict.Restore(accepted);
            Assert.That(strict.IsCaseReportPageSubmitted(CaseId, "pageOne"), Is.False);
        }

        [Test]
        public void GraphCoverageChecksReachableFieldProvidersAndAlternativeAnswers()
        {
            CodeCaseDocument document = Draft();
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportSources("recordA", Field("description", Datum.Text("Confirmed"))).Select(source => source.nodeId),
                Does.Contain("recordContent"));
            Assert.That(plan.ReportSources("recordA", Field("description", Datum.Text("Wrong"))), Is.Empty);
            Assert.That(plan.ReportSources("recordB"), Is.Not.Empty);
            Assert.That(plan.ReportSources("recordB", Field("description")), Is.Empty);
            Assert.That(plan.ReportWarnings(), Is.Empty);
            document.links.RemoveAll(link => link.to == "recordContent");
            plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportSources("recordA", Field("description")), Is.Empty);
            Assert.That(plan.ReportWarnings().Single(), Does.Contain("Who and which record?"));
            Reveal(document, "alternateContent", "proceed", "recordB", "description");
            Assert.That(new CodeCaseBranchPlan(document, new KernelRuntime()).ReportWarnings(), Is.Empty);
            document.objects.Single(item => item.id == "recordB").fields[0].value = Datum.Text("");
            Assert.That(new CodeCaseBranchPlan(document, new KernelRuntime()).ReportWarnings().Single(), Does.Contain("Who and which record?"));
        }

        [Test]
        public void GraphCoverageDoesNotCombineMutuallyExclusiveMailChoices()
        {
            CodeCaseDocument document = Draft();
            // The second page can now only be acquired on the declined route.
            document.links.RemoveAll(link => link.to == "finalInformation");
            Wire(document, "decline", "finalInformation");
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportSources("sealedObject", Field("description")), Is.Empty);
            Assert.That(plan.ReportWarnings().Single(), Does.Contain("마지막 질문"));

            // When both choices open the form, each slot is individually covered,
            // but no one route can satisfy both pages.
            document.report.startNodeId = "";
            plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportSources("sealedObject", Field("description")), Is.Not.Empty);
            Assert.That(plan.ReportWarnings().Single(), Does.Contain("서로 다른 메일 선택지"));
        }

        [Test]
        public void DefaultReportStartRequiresTheEntryMailChoice()
        {
            CodeCaseDocument document = Draft();
            document.report.startNodeId = "";
            KernelRuntime runtime = Play(document);
            runtime.ReadMail(MailId);
            Assert.That(runtime.GetCaseReport(CaseId), Is.Null);
            runtime.ChooseMail(MailId, "proceed");
            Assert.That(runtime.GetCaseReport(CaseId), Is.Not.Null);
        }

        [Test]
        public void ReportSpecificationRoundTripsAndInvalidReferencesAreRejected()
        {
            CodeCaseDocument document = CodeCaseAsset.Read(JsonUtility.ToJson(Draft()));
            Assert.That(document.report.pages[0].questions[0].slots[1].alternatives.Length, Is.EqualTo(2));
            Assert.That(document.report.pages[0].questions[0].slots[1].alternatives[0].fields[0].expected.text, Is.EqualTo("Confirmed"));
            document.report.pages[0].questions[0].slots[0].alternatives[0].fields[0].code = "undefined";
            Assert.That(() => Play(document), Throws.TypeOf<CommandException>().With.Message.Contains("필수 속성"));
        }

        [Test]
        public void ObservedValueRequirementsDistinguishUnknownFromZeroFalseAndConfirmedAbsence()
        {
            Assert.That(Field("value").Accepts(Datum.Empty), Is.False);
            Assert.That(Field("value").Accepts(Datum.Number(0)), Is.True);
            Assert.That(Field("value").Accepts(Datum.Boolean(false)), Is.True);
            Assert.That(Field("value", Datum.Boolean(false)).Accepts(Datum.Boolean(false)), Is.True);
            Assert.That(Field("value").Accepts(Datum.List()), Is.False);
            Assert.That(Field("value", Datum.List()).Accepts(Datum.List()), Is.True);
            Assert.That(Field("value", Datum.Text("")).Accepts(Datum.Text("")), Is.False);
            Assert.That(Field("value", Datum.Text("", "confirmation")).Accepts(Datum.Text("", "denial")), Is.False);
            Assert.That(Field("value", Datum.Text("", "confirmation")).Accepts(Datum.Text("Confirmed", "confirmation")), Is.True);
        }

        private static CodeCaseDocument CheckpointDraft()
        {
            CodeCaseDocument document = Draft();
            Assert.That(CodeCaseReportGraph.UpgradeLegacy(document), Is.True);
            CaseNode[] pages = CodeCaseReportGraph.OrderedNodes(document);
            CaseNode first = pages[0], second = pages[1];
            first.reportPage.title = "사건 정보 확인";
            first.reportPage.questions[0].slots = new[] { first.reportPage.questions[0].slots[0] };
            second.reportPage.title = "정황 파악";
            Wire(document, "witnessAge", first.id);
            Wire(document, first.id, "inspect");
            Wire(document, first.id, second.id);
            Wire(document, "inspected", second.id);
            document.objects.Add(new CaseObject { id = "handoff", schema = "Document", label = "추가 조사 안내",
                fields = new[] { new CaseField { code = "description", value = Datum.Text("Next task") } } });
            Reveal(document, "handoffInfo", first.id, "handoff", "description");
            return document;
        }

        [Test]
        public void ApprovedCheckpointsUnlockCommandsAndInformationButTheNextPageWaitsForItsOwnPrerequisites()
        {
            CodeCaseDocument document = CheckpointDraft();
            var runtime = Play(document);
            Start(runtime);
            CaseReportView firstView = runtime.GetCaseReport(CaseId);
            Assert.That(firstView.pageId, Is.EqualTo("pageOne"));
            Assert.That(firstView.pageTitle, Is.EqualTo("사건 정보 확인"));
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.False);
            Assert.That(runtime.IsDiscovered("handoff"), Is.False);

            Set(runtime, "pageOne", "witnessSlot", "interviewee");
            CaseReportSubmission first = runtime.SubmitCaseReportPage(CaseId, "pageOne");
            Assert.That(first.accepted, Is.True); Assert.That(first.completed, Is.False);
            Assert.That(runtime.IsCaseReportPageSubmitted(CaseId, "pageOne"), Is.True);
            Assert.That(runtime.IsCaseReportPageSubmitted(CaseId, "pageTwo"), Is.False);
            Assert.That(runtime.IsDiscovered("handoff"), Is.True);
            Assert.That(runtime.LastKnownValue("handoff", "description").text, Is.EqualTo("Next task"));
            Assert.That(runtime.GetTrigger("case." + CaseId + ".resolved"), Is.False);
            Assert.That(runtime.GetTrigger("next.case.ready"), Is.False);
            CaseReportView pending = runtime.GetCaseReport(CaseId);
            Assert.That(pending.pageNumber, Is.EqualTo(2)); Assert.That(pending.waiting, Is.True);
            Assert.That(pending.IsFinal, Is.False, "A locked final page must not be announced.");
            Assert.That(pending.pageId, Is.Null.Or.Empty); Assert.That(pending.pageTitle, Is.Null.Or.Empty);
            Assert.That(pending.questions, Is.Empty); Assert.That(runtime.CaseReportDataOptions(CaseId), Is.Empty);
            Assert.That(runtime.SetCaseReportAnswer(CaseId, "pageTwo", "finalSlot", "sealedObject"), Is.False);
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageTwo").accepted, Is.False);

            // A saved checkpoint receipt is also the command's permission condition.
            KernelSnapshot saved = JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(runtime.Capture()));
            runtime = Play(document); runtime.Restore(saved);
            Assert.That(runtime.GetCaseReport(CaseId).waiting, Is.True);
            Assert.That(runtime.IsCaseReportPageSubmitted(CaseId, "pageOne"), Is.True);
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.True);
            runtime.Tick(1);
            Assert.That(runtime.GetCaseReport(CaseId).waiting, Is.False);
            Assert.That(runtime.GetCaseReport(CaseId).IsFinal, Is.True);
            Assert.That(runtime.GetCaseReport(CaseId).pageTitle, Is.EqualTo("정황 파악"));
            Set(runtime, "pageTwo", "finalSlot", "sealedObject");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageTwo").completed, Is.True);
            Assert.That(runtime.IsCaseReportPageSubmitted(CaseId, "pageTwo"), Is.True);
            Assert.That(runtime.GetTrigger("next.case.ready"), Is.True);
            Assert.That(runtime.GetTrigger("case." + CaseId + ".resolved"), Is.True);
        }

        [Test]
        public void EachCheckpointsProvidersExcludeItsOwnAndLaterUnlocks()
        {
            CodeCaseDocument document = CheckpointDraft();
            CaseNode[] pages = CodeCaseReportGraph.OrderedNodes(document);
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportWarnings(), Is.Empty);
            Assert.That(plan.ReportSources(pages[0], "interviewee", Field("age")), Is.Not.Empty);
            Assert.That(plan.ReportSources(pages[0], "handoff", Field("description")), Is.Empty);
            Assert.That(plan.ReportSources(pages[0], "sealedObject"), Is.Empty);
            Assert.That(plan.ReportSources(pages[1], "handoff", Field("description")).Select(source => source.nodeId), Does.Contain("handoffInfo"));
            Assert.That(plan.ReportSources(pages[1], "sealedObject", Field("description")).Select(source => source.nodeId), Does.Contain("finalInformation"));

            pages[0].reportPage.questions[0].slots = pages[0].reportPage.questions[0].slots
                .Append(Slot("selfDependency", Answer("handoff", Field("description")))).ToArray();
            plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportWarnings().Any(warning => warning.Contains("답안 1") && warning.Contains("이 답안 제출 전에")), Is.True);
            Assert.That(plan.ReportWarnings().Any(warning => warning.Contains("답안 2") && warning.Contains("이전 답안")), Is.True);
            Assert.That(plan.ReportSources(pages[1], "sealedObject"), Is.Empty);
        }

        [Test]
        public void ReorderingAReportIsIndependentFromItsPositionAndRestoringDoesNotSkipTheNewFirstPage()
        {
            CodeCaseDocument document = CheckpointDraft();
            CaseNode[] pages = CodeCaseReportGraph.OrderedNodes(document);
            string firstId = pages[0].reportPage.id;
            pages[0].x = 5000; pages[1].x = -5000;
            Assert.That(CodeCaseReportGraph.OrderedNodes(document)[0].reportPage.id, Is.EqualTo(firstId));
            var runtime = Play(document); Start(runtime);
            Set(runtime, "pageOne", "witnessSlot", "interviewee");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.True);
            KernelSnapshot saved = runtime.Capture();

            Assert.That(CodeCaseReportGraph.Move(document, pages[1].id, 1), Is.True);
            Assert.That(CodeCaseReportGraph.OrderedNodes(document).Select(node => node.reportPage.id), Is.EqualTo(new[] { "pageTwo", "pageOne" }));
            // The new first page depends on the second: report verification detects
            // the impossible sequence instead of treating that later page as approved.
            Assert.That(new CodeCaseBranchPlan(document, new KernelRuntime()).ReportWarnings().Any(w => w.Contains("답안 1")), Is.True);
            runtime = Play(document); runtime.Restore(saved);
            Assert.That(runtime.IsCaseReportPageSubmitted(CaseId, "pageOne"), Is.False);
            Assert.That(runtime.GetCaseReport(CaseId).pageNumber, Is.EqualTo(1));
            Assert.That(runtime.GetCaseReport(CaseId).waiting, Is.True);
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.False);
        }

        [Test]
        public void ChangingTheOrderOfIndependentReportCardsChangesTheActualSubmissionSequence()
        {
            CodeCaseDocument document = Draft();
            CodeCaseReportGraph.UpgradeLegacy(document);
            CaseNode[] nodes = CodeCaseReportGraph.OrderedNodes(document);
            Assert.That(CodeCaseReportGraph.Move(document, nodes[1].id, 1), Is.True);
            var runtime = Play(document); Start(runtime);
            Assert.That(runtime.GetCaseReport(CaseId).pageId, Is.EqualTo("pageTwo"));
            Assert.That(runtime.SetCaseReportAnswer(CaseId, "pageOne", "witnessSlot", "interviewee"), Is.False);
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.True); runtime.Tick(1);
            Set(runtime, "pageTwo", "finalSlot", "sealedObject");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageTwo").accepted, Is.True);
            Assert.That(runtime.GetCaseReport(CaseId).pageId, Is.EqualTo("pageOne"));
            Set(runtime, "pageOne", "witnessSlot", "interviewee"); Set(runtime, "pageOne", "recordSlot", "recordA");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").completed, Is.True);
        }

        [Test]
        public void StageVerificationDoesNotMixAnswersFromIncompatibleMailChoices()
        {
            CodeCaseDocument document = CheckpointDraft();
            CaseNode[] checkpoints = CodeCaseReportGraph.OrderedNodes(document);
            document.report.startNodeId = "";
            document.links.RemoveAll(link => link.to == "finalInformation");
            Wire(document, "decline", "finalInformation");
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportAnswerCovered(checkpoints[0], Answer("interviewee", Field("age"))), Is.True);
            Assert.That(plan.ReportAnswerCovered(checkpoints[1], Answer("sealedObject", Field("description"))), Is.False);
            Assert.That(plan.ReportWarnings().Any(warning => warning.Contains("답안 2") && warning.Contains("제공하는 경로")), Is.True);
        }

        [Test]
        public void LegacyFormsConvertToGraphNodesWithoutChangingTheAcceptedPageAndQuestionIds()
        {
            CodeCaseDocument document = Draft();
            var runtime = Play(document); Start(runtime);
            Assert.That(runtime.Execute("interviewee.look()").Success, Is.True); runtime.Tick(1);
            Set(runtime, "pageOne", "witnessSlot", "interviewee"); Set(runtime, "pageOne", "recordSlot", "recordA");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageOne").accepted, Is.True);
            KernelSnapshot saved = runtime.Capture();
            Assert.That(CodeCaseReportGraph.UpgradeLegacy(document), Is.True);
            Assert.That(CodeCaseReportGraph.UpgradeLegacy(document), Is.False);
            Assert.That(document.report.pages, Is.Empty);
            Assert.That(document.report.startNodeId, Is.EqualTo("proceed"));
            document = CodeCaseAsset.Read(JsonUtility.ToJson(document));
            Assert.That(CodeCaseReportGraph.OrderedNodes(document).Select(node => node.reportPage.id), Is.EqualTo(new[] { "pageOne", "pageTwo" }));
            runtime = Play(document); runtime.Restore(saved);
            Assert.That(runtime.IsCaseReportPageSubmitted(CaseId, "pageOne"), Is.True);
            Assert.That(runtime.GetCaseReport(CaseId).pageId, Is.EqualTo("pageTwo"));
            Set(runtime, "pageTwo", "finalSlot", "sealedObject");
            Assert.That(runtime.SubmitCaseReportPage(CaseId, "pageTwo").completed, Is.True);
        }

        [Test]
        public void CopyingCheckpointCardsPreservesRelativeOrderAndRemapsAnswersAndReceiptIds()
        {
            CodeCaseDocument source = CheckpointDraft();
            CaseNode[] original = CodeCaseReportGraph.OrderedNodes(source);
            original[0].phase = "01  접수";
            original[0].reportPage.lead = "Ask again";
            original[0].reportPage.leadKey = "receipt.lead";
            source.translations = source.translations.Append(new TextTranslation
                { key = "receipt.lead", language = "ko", text = "증인에게 다시 묻는다." }).ToArray();
            string clipboard = CodeCaseGraphClipboard.Copy(source, original.Select(node => node.id));
            var destination = new CodeCaseDocument { id = "otherCase", title = "Other case" };
            Node(destination, "mail", CaseNodeKind.Mail);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, clipboard, 100, 300);
            Assert.That(paste.Nodes.Length, Is.EqualTo(2));
            Assert.That(paste.Objects.Select(item => item.label), Does.Contain("Witness").And.Contain("Unseen"));
            paste.Apply(destination);
            CaseNode[] copied = CodeCaseReportGraph.OrderedNodes(destination);
            Assert.That(copied.Select(node => node.reportOrder), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(copied.Select(node => node.reportPage.title), Is.EqualTo(original.Select(node => node.reportPage.title)));
            Assert.That(copied[0].phase, Is.EqualTo(original[0].phase));
            Assert.That(copied[0].reportPage.lead, Is.EqualTo("Ask again"));
            Assert.That(destination.translations.Single(t => t.key == copied[0].reportPage.leadKey).text, Is.EqualTo("증인에게 다시 묻는다."));
            Assert.That(copied.Select(node => node.reportPage.id), Is.Not.EqualTo(original.Select(node => node.reportPage.id)));
            for (int i = 0; i < copied.Length; i++)
            {
                CaseReportQuestion question = copied[i].reportPage.questions[0];
                Assert.That(question.id, Is.Not.EqualTo(original[i].reportPage.questions[0].id));
                Assert.That(question.slots[0].id, Is.Not.EqualTo(original[i].reportPage.questions[0].slots[0].id));
                Assert.That(destination.objects.Any(item => item.id == question.slots[0].alternatives[0].entityId), Is.True);
            }
            var duplicate = CodeCaseGraphClipboard.PreparePaste(destination, CodeCaseGraphClipboard.Copy(destination, copied.Select(node => node.id)), 900, 300);
            duplicate.Apply(destination);
            Assert.That(CodeCaseReportGraph.OrderedNodes(destination).Select(node => node.reportOrder), Is.EqualTo(new[] { 1, 2, 3, 4 }));
            Assert.That(CodeCaseReportGraph.OrderedNodes(destination).Select(node => node.reportPage.id).Distinct().Count(), Is.EqualTo(4));
        }
    }
}
