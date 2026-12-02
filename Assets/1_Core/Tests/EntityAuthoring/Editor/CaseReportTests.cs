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
    }
}
