using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests
{
    public sealed class CodeCaseConversationBlockTests
    {
        private static CaseNode Add(CodeCaseDocument document, CaseNodeKind kind, string id, string owner = "")
        {
            var node = new CaseNode { id = id, title = id, kind = kind, conversationId = owner, x = document.nodes.Count * 400 };
            document.nodes.Add(node);
            return node;
        }
        private static void Wire(CodeCaseDocument document, CaseNode from, CaseNode to) =>
            document.links.Add(new CaseLink { from = from.id, to = to.id });
        private static TerminalDialogueLine Line(string text) => new TerminalDialogueLine { text = text, charactersPerSecond = 1000, pauseAfter = 0 };
        private static CaseNode Step(CodeCaseDocument document, CaseNode root, string id, string text)
        {
            var node = Add(document, CaseNodeKind.Dialogue, id, root.id);
            node.dialogueStep = new TerminalConversationStep { id = id, lines = new[] { Line(text) } };
            return node;
        }

        private static CodeCaseDocument BranchCase()
        {
            var document = new CodeCaseDocument { id = "branchCase", title = "Branch" };
            CaseNode mail = Add(document, CaseNodeKind.Mail, "mail");
            mail.mail.body = "신고 [[common|처음 보는 단서]]";
            CaseNode choice = Add(document, CaseNodeKind.MailChoice, "accept");
            CaseNode root = Add(document, CaseNodeKind.Conversation, "call");
            root.conversationSettings.advanceWithEnter = false;
            CaseNode ask = Step(document, root, "ask", "어떤 선택을 하시겠습니까?");
            CaseNode yes = Step(document, root, "yes", "첫 번째 경로");
            CaseNode no = Step(document, root, "no", "두 번째 경로 [[right|두 번째 인물]]");
            CaseNode end = Step(document, root, "end", "마지막 메시지 [[ending|마지막 인물]]");
            ask.dialogueStep.answers = new[]
            {
                new TerminalAnswer { key = "y", nextStepId = yes.id, reply = new[] { Line("[[left|첫 번째 인물]]") } },
                new TerminalAnswer { key = "n", nextStepId = no.id }
            };
            Wire(document, mail, choice); Wire(document, choice, root); Wire(document, root, ask);
            Wire(document, yes, end); Wire(document, no, end);
            foreach (string id in new[] { "common", "left", "right", "ending", "after" })
                document.objects.Add(new CaseObject { id = id, schema = "Person", label = id,
                    fields = new[] { new CaseField { code = "description", value = Datum.Text("Hidden details") } } });
            CaseNode after = Add(document, CaseNodeKind.Information, "completedInfo");
            after.informationId = "after"; after.informationFields = new[] { "description" };
            Wire(document, root, after);
            return document;
        }

        [Test]
        public void LegacyDialogueChainsBecomeMembersWithoutChangingCheckpointOrWireIds()
        {
            var document = new CodeCaseDocument { id = "legacy" };
            CaseNode root = Add(document, CaseNodeKind.Conversation, "call");
            CaseNode first = Add(document, CaseNodeKind.Dialogue, "first");
            CaseNode second = Add(document, CaseNodeKind.Dialogue, "second");
            first.dialogue = Line("Legacy [[witness|witness]]");
            second.dialogue = Line("Next");
            Wire(document, root, first); Wire(document, first, second);
            Assert.That(CodeCaseConversationGraph.Upgrade(document), Is.True);
            Assert.That(CodeCaseConversationGraph.Members(document, root.id).Select(node => node.id), Is.EqualTo(new[] { "first", "second" }));
            Assert.That(first.conversationId, Is.EqualTo(root.id));
            Assert.That(CodeCaseCardContent.Read(first, CaseCardField.Dialogue), Is.EqualTo("Legacy [[witness|witness]]"));
            Assert.That(CodeCaseCardContent.Write(first, CaseCardField.Dialogue, "Edited [[witness|witness]]"), Is.True);
            TerminalConversationDefinition definition = CodeCaseConversationGraph.BuildDefinition(document, root);
            Assert.That(definition.EntryStep.id, Is.EqualTo("first"));
            Assert.That(definition.EntryStep.lines.Single().text, Is.EqualTo("Edited [[witness|witness]]"));
            Assert.That(definition.NextStep(definition.EntryStep).id, Is.EqualTo("second"));
            Assert.That(document.links.Select(link => (link.from, link.to)), Is.EqualTo(new[] { ("call", "first"), ("first", "second") }));
            Assert.That(CodeCaseConversationGraph.Upgrade(document), Is.False);
        }

        [Test]
        public void TheCompiledBlockDeliversOnlyItsChosenStepsAndPublishesCompletionInformationAtTheEnd()
        {
            CodeCaseDocument document = BranchCase();
            var runtime = new KernelRuntime();
            CodeCaseCompiler.Install(runtime, new[] { document });
            string mail = CodeCaseCompiler.MailId(document.id), call = CodeCaseCompiler.ConversationId(document.id, "call");
            runtime.ReadMail(mail);
            Assert.That(runtime.IsIdentityOnly("common"), Is.True);
            Assert.That(runtime.LastKnownValue("common", "description").kind, Is.EqualTo(DataKind.Empty));
            Assert.That(runtime.IsDiscovered("after"), Is.False);
            runtime.ChooseMail(mail, "accept");
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.TerminalAwaitingAnswer, Is.True);
            Assert.That(runtime.GetTrigger(CodeCaseCompiler.ConversationCompletedFlag(document.id, "call")), Is.False);
            Assert.That(runtime.Execute("n").Success, Is.True);
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.ConversationProgress(call).completedStepIds, Is.EqualTo(new[] { "ask", "no", "end" }));
            Assert.That(runtime.IsIdentityOnly("right"), Is.True);
            Assert.That(runtime.IsDiscovered("left"), Is.False);
            Assert.That(runtime.IsIdentityOnly("ending"), Is.True);
            Assert.That(runtime.GetTrigger(CodeCaseCompiler.ConversationCompletedFlag(document.id, "call")), Is.True);
            Assert.That(runtime.LastKnownValue("after", "description").text, Is.EqualTo("Hidden details"));
        }

        [Test]
        public void BranchProjectionTreatsMentionedObjectsAsIdentityAndDoesNotCombineExclusiveRoutes()
        {
            CodeCaseDocument document = BranchCase();
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            CaseNode mail = document.EntryMail;
            CaseNode ask = document.nodes.Single(node => node.id == "ask");
            CaseNode yes = document.nodes.Single(node => node.id == "yes");
            CaseNode no = document.nodes.Single(node => node.id == "no");
            CaseNode end = document.nodes.Single(node => node.id == "end");
            CaseNode root = document.nodes.Single(node => node.id == "call");
            string[] Known(CaseNode node) => plan.KnownAt(node).Select(value => value.id).ToArray();
            Assert.That(plan.CanOfferCommands(mail), Is.True);
            Assert.That(Known(mail), Does.Contain("common"));
            Assert.That(Known(ask), Does.Not.Contain("after").And.Not.Contain("ending"));
            Assert.That(Known(yes), Does.Contain("left").And.Not.Contain("right"));
            Assert.That(Known(no), Does.Contain("right").And.Not.Contain("left"));
            Assert.That(Known(end), Does.Contain("ending").And.Not.Contain("left").And.Not.Contain("right"));
            Assert.That(Known(root), Does.Contain("common").And.Contain("ending").And.Contain("after").And.Not.Contain("left"));
            Assert.That(plan.RevealedBefore(end, "common"), Does.Contain("name").And.Not.Contain("description"));
        }

        [Test]
        public void CopyingTheOuterBlockIncludesItsMembersAndRemapsAnswerRoutesAndOwnership()
        {
            CodeCaseDocument source = BranchCase(), destination = new CodeCaseDocument { id = "other" };
            Add(destination, CaseNodeKind.Mail, "mail");
            string text = CodeCaseGraphClipboard.Copy(source, new[] { "call" });
            CaseGraphClipboardData data = CodeCaseGraphClipboard.Read(text);
            Assert.That(data.nodes.Length, Is.EqualTo(5));
            Assert.That(data.nodes.All(node => node.kind == CaseNodeKind.Conversation || node.conversationId == "call"), Is.True);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, text, 100, 200);
            CaseNode root = paste.Nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode ask = paste.Nodes.Single(node => node.title == "ask");
            CaseNode yes = paste.Nodes.Single(node => node.title == "yes");
            Assert.That(root.id, Is.Not.EqualTo("call"));
            Assert.That(ask.conversationId, Is.EqualTo(root.id));
            Assert.That(ask.dialogueStep.id, Is.EqualTo(ask.id));
            Assert.That(ask.dialogueStep.answers[0].nextStepId, Is.EqualTo(yes.id));
            Assert.That(ObjectReferenceText.Parse(ask.dialogueStep.answers[0].reply.Single().text).Spans.Single().Id,
                Is.EqualTo(paste.Objects.Single(item => item.label == "left").id));
            paste.Apply(destination);
            TerminalConversationDefinition rebuilt = CodeCaseConversationGraph.BuildDefinition(destination, root);
            Assert.That(rebuilt.NextStep(rebuilt.EntryStep, "y").id, Is.EqualTo(yes.id));
            Assert.That(CodeCaseConversationGraph.Members(destination, root.id).Length, Is.EqualTo(4));
        }

        [Test]
        public void PastingOnlyAStepIntoABlockDoesNotReconnectItsExternalBranch()
        {
            CodeCaseDocument document = BranchCase();
            string json = CodeCaseGraphClipboard.Copy(document, new[] { "ask" });
            CaseGraphClipboardData data = CodeCaseGraphClipboard.Read(json);
            Assert.That(data.nodes.Single().conversationId, Is.Empty);
            Assert.That(data.nodes.Single().dialogueStep.answers.All(answer => string.IsNullOrEmpty(answer.nextStepId)), Is.True);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(document, json, 400, 500, conversationOwnerId: "call");
            Assert.That(paste.Nodes.Single().conversationId, Is.EqualTo("call"));
            Assert.That(paste.Links, Is.Empty);
            Assert.That(paste.Nodes.Single().dialogueStep.answers.All(answer => answer.endConversation), Is.True);
        }

        [Test]
        public void TheExistingOnboardingAssetRoundTripsThroughTheSameConversationEditorModel()
        {
            TerminalConversationAsset asset = TerminalOnboarding.Create();
            TerminalConversationDefinition source = asset.conversation;
            CodeCaseDocument draft = CodeCaseConversationGraph.CreateDraft(source, "Tutorial");
            CaseNode root = draft.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            TerminalConversationDefinition rebuilt = CodeCaseConversationGraph.BuildDefinition(draft, root, source);
            Assert.That(rebuilt.id, Is.EqualTo(source.id));
            Assert.That(rebuilt.requiredMailAccepted, Is.EqualTo(source.requiredMailAccepted));
            Assert.That(rebuilt.connectionMode, Is.EqualTo(TerminalConnectionMode.Incoming));
            Assert.That(rebuilt.redialSeconds, Is.EqualTo(source.redialSeconds));
            Assert.That(rebuilt.unlockCommandsByStep, Is.True);
            Assert.That(rebuilt.steps.Select(step => step.id), Is.EqualTo(source.steps.Select(step => step.id)));
            Assert.That(rebuilt.steps.SelectMany(step => step.lines).Select(line => line.textKey),
                Is.EqualTo(source.steps.SelectMany(step => step.lines).Select(line => line.textKey)));
            Assert.That(rebuilt.steps.Select(step => step.goal.kind), Is.EqualTo(source.steps.Select(step => step.goal.kind)));
            Assert.That(rebuilt.steps.SelectMany(step => step.previousIds), Is.EqualTo(source.steps.SelectMany(step => step.previousIds)));
            Assert.That(rebuilt.onComplete.triggers.Single().id, Is.EqualTo("terminal.onboarding.complete"));
        }
        [Test]
        public void ReportCoverageDoesNotCombineIncompatibleAnswerRoutesOrTreatAHintAsAField()
        {
            CodeCaseDocument document = BranchCase();
            var left = new CaseReportAnswer { entityId = "left" };
            var right = new CaseReportAnswer { entityId = "right" };
            document.report.pages = new[]
            {
                new CaseReportPage { id = "page", questions = new[]
                {
                    new CaseReportQuestion { id = "question", prompt = "둘 다 제출", slots = new[]
                    {
                        new CaseReportSlot { id = "left", alternatives = new[] { left } },
                        new CaseReportSlot { id = "right", alternatives = new[] { right } }
                    } }
                } }
            };
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportAnswerCovered(left), Is.True);
            Assert.That(plan.ReportAnswerCovered(right), Is.True);
            Assert.That(plan.ReportWarnings().Single(), Does.Contain("대화 분기"));
            Assert.That(plan.ReportSources("left", new CaseReportField { code = "description" }), Is.Empty);
        }
    }
}
