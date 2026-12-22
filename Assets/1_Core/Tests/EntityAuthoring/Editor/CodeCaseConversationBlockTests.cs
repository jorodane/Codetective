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

        private static CaseNode[] AddInvestigationBranch(CodeCaseDocument document)
        {
            CaseNode yes = document.nodes.Single(node => node.id == "yes");
            CaseNode info = Add(document, CaseNodeKind.Information, "witnessInfo");
            info.informationId = "left";
            info.informationFields = new[] { "description" };
            Wire(document, yes, info);
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            CaseNode command = Add(document, CaseNodeKind.Command, "describeWitness");
            command.command = plan.UnlockedCommands(info).Single(candidate => candidate.targetId == "left" && candidate.code == "describe");
            Wire(document, info, command);
            CaseNode response = Add(document, CaseNodeKind.Response, "witnessResponse");
            response.response.result = Datum.Text("A new clue");
            Wire(document, command, response);
            document.objects.Add(new CaseObject { id = "finding", schema = "Document", label = "Finding",
                fields = new[] { new CaseField { code = "description", value = Datum.Text("Evidence from the command") } } });
            CaseNode finding = Add(document, CaseNodeKind.Information, "findingInfo");
            finding.informationId = "finding";
            finding.informationFields = new[] { "description" };
            Wire(document, response, finding);
            return new[] { info, command, response, finding };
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
        public void LegacyInvestigationBranchesMoveInsideTheirBlockAndKeepTheirLayoutAndLinks()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            CaseNode yes = document.nodes.Single(node => node.id == "yes");
            branch[0].x = yes.x; branch[0].y = yes.y;
            float[] oldX = branch.Select(node => node.x).ToArray();
            float[] oldY = branch.Select(node => node.y).ToArray();
            var links = document.links.Select(link => (link.from, link.to)).ToArray();

            Assert.That(CodeCaseConversationGraph.Upgrade(document), Is.True);
            Assert.That(branch.All(node => node.conversationId == "call"), Is.True);
            Assert.That(branch.Select(node => node.x), Is.EqualTo(oldX));
            Assert.That(branch[0].y, Is.GreaterThan(yes.y + CodeCaseGraphLayout.Size(yes).Height));
            Assert.That(branch.Select((node, i) => node.y - oldY[i]).Distinct().Count(), Is.EqualTo(1));
            Assert.That(document.links.Select(link => (link.from, link.to)), Is.EqualTo(links));
            Assert.That(CodeCaseConversationGraph.Upgrade(document), Is.False);
            Assert.That(CodeCaseConversationGraph.Members(document, "call").Length, Is.EqualTo(8));
            Assert.That(CodeCaseConversationGraph.ExpandSelection(document, new[] { "call" }),
                Does.Contain("findingInfo").And.Not.Contain("completedInfo"));

            // Once scoped, even an unfinished/disconnected branch remains on
            // the nested canvas so the author can reconnect it there.
            document.links.RemoveAll(link => link.from == yes.id && link.to == branch[0].id);
            Assert.That(branch.All(node => CodeCaseConversationGraph.OwnerId(document, node) == "call"), Is.True);
        }

        [Test]
        public void SendingACommandToParentPreservesItsPrerequisitesAndDoesNotMoveTheAcquiredInformation()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode root = document.nodes.Single(node => node.id == "call");
            CaseNode[] branch = AddInvestigationBranch(document);
            CodeCaseConversationGraph.Upgrade(document);
            // The new branch must be laid out using the outer card, not its
            // independently moved entry inside the call.
            CodeCaseGraphLayout.Move(root, 5000, 700, root.id);
            CaseNode obstacle = document.nodes.Single(node => node.id == "completedInfo");
            obstacle.x = root.x + CodeCaseGraphLayout.Size(root).Width + 76;
            obstacle.y = root.y;
            var wires = document.links.Select(link => (link.from, link.to)).ToArray();
            var infoPosition = CodeCaseGraphLayout.Position(branch[0], root.id);
            float distance = branch[2].x - branch[1].x;

            CaseNode[] moved = CodeCaseConversationGraph.SendToParent(document, root.id, new[] { branch[1].id });
            Assert.That(moved.Select(node => node.id), Is.EquivalentTo(branch.Skip(1).Select(node => node.id)));
            Assert.That(moved.All(CodeCaseConversationGraph.ExplicitParent), Is.True);
            Assert.That(moved.All(node => string.IsNullOrEmpty(node.conversationId)), Is.True);
            Assert.That(branch[0].conversationId, Is.EqualTo(root.id));
            Assert.That(CodeCaseGraphLayout.Position(branch[0], root.id), Is.EqualTo(infoPosition));
            Assert.That(branch[1].x, Is.EqualTo(obstacle.x));
            Assert.That(branch[1].y, Is.GreaterThan(obstacle.y + CodeCaseGraphLayout.Size(obstacle).Height));
            Assert.That(branch[2].x - branch[1].x, Is.EqualTo(distance));
            Assert.That(document.links.Select(link => (link.from, link.to)), Is.EqualTo(wires));
            Assert.That(CodeCaseConversationGraph.Members(document, root.id).Select(node => node.id),
                Is.EquivalentTo(new[] { "ask", "yes", "no", "end", "witnessInfo" }));
            Assert.That(CodeCaseConversationGraph.ExpandSelection(document, new[] { root.id }), Does.Not.Contain(branch[1].id));
            Assert.That(new CodeCaseCompiler(document).Warnings().Any(warning => warning.Contains("여러 그래프에 걸친")), Is.False);

            CodeCaseDocument reloaded = CodeCaseAsset.Read(JsonUtility.ToJson(document));
            Assert.That(CodeCaseConversationGraph.Upgrade(reloaded), Is.False);
            Assert.That(reloaded.nodes.Where(node => moved.Any(item => item.id == node.id)).All(node =>
                CodeCaseConversationGraph.ExplicitParent(node) && CodeCaseConversationGraph.OwnerId(reloaded, node) == ""), Is.True);
        }

        [Test]
        public void ExportedCommandsHaveOneInnerExitWithTheirOriginalDependencyWiresButNoDuplicateRuntimeNode()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            CaseNode clue = branch[0], command = branch[1];
            CaseNode extra = Add(document, CaseNodeKind.Information, "secondInfo");
            extra.informationId = "common";
            Wire(document, document.nodes.Single(node => node.id == "yes"), extra);
            Wire(document, extra, command);
            CodeCaseConversationGraph.Upgrade(document);
            CodeCaseConversationGraph.SendToParent(document, "call", new[] { command.id });
            int count = document.nodes.Count;
            CaseParentExit exit = CodeCaseConversationGraph.ParentExits(document, "call").Single();
            Assert.That(exit.Target, Is.SameAs(command));
            Assert.That(exit.Inputs.Select(link => link.from), Is.EquivalentTo(new[] { clue.id, extra.id }));
            Assert.That(exit.Inputs.All(link => link.to == command.id), Is.True);
            Assert.That(document.nodes.Count, Is.EqualTo(count));
            Assert.That(document.nodes.Contains(exit.Layout), Is.False);
            var position = CodeCaseGraphLayout.Position(exit.Layout);
            CodeCaseGraphLayout.Move(command, 1000, 2000);
            Assert.That(CodeCaseGraphLayout.Position(CodeCaseConversationGraph.ParentExits(document, "call").Single().Layout), Is.EqualTo(position));
            CodeCaseDocument reloaded = CodeCaseAsset.Read(JsonUtility.ToJson(document));
            Assert.That(CodeCaseConversationGraph.ParentExits(reloaded, "call").Single().Target.id, Is.EqualTo(command.id));
            Assert.That(CodeCaseConversationGraph.Members(reloaded, "call").Any(node => node.id == command.id), Is.False);
        }

        [Test]
        public void OnlyAnExplicitlyExportedRootCompletionLinkIsShownAsAnInnerExit()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode after = document.nodes.Single(node => node.id == "completedInfo");
            CodeCaseConversationGraph.SetScope(after, "");
            Assert.That(CodeCaseConversationGraph.ParentExits(document, "call"), Is.Empty);
            after.parentExitFrom = "call";
            Assert.That(CodeCaseConversationGraph.ParentExits(document, "call").Single().Target, Is.SameAs(after));
            string json = CodeCaseGraphClipboard.Copy(document, new[] { "call", after.id });
            var destination = new CodeCaseDocument { id = "other" };
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, json, 100, 100);
            CaseNode root = paste.Nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            paste.Apply(destination);
            Assert.That(CodeCaseConversationGraph.ParentExits(destination, root.id).Single().Target.parentExitFrom, Is.EqualTo(root.id));
        }

        [TestCase("y", true, false)]
        [TestCase("n", false, false)]
        [TestCase("y", true, true)]
        [TestCase("n", false, true)]
        public void CluesUnlockCommandsDuringTheSelectedDialogueEvenWhenTheCommandIsSentToParent(string answer, bool chosen, bool exported)
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            CaseNode end = document.nodes.Single(node => node.id == "end");
            end.dialogueStep.answers = new[] { new TerminalAnswer { key = "ok", endConversation = true } };
            CodeCaseConversationGraph.Upgrade(document);
            if (exported)
                CodeCaseConversationGraph.SendToParent(document, "call", new[] { branch[1].id });
            var runtime = new KernelRuntime();
            CodeCaseCompiler.Install(runtime, new[] { document });
            string mail = CodeCaseCompiler.MailId(document.id), call = CodeCaseCompiler.ConversationId(document.id, "call");
            string completed = CodeCaseCompiler.ConversationCompletedFlag(document.id, "call");
            string commandId = document.id + "." + branch[1].id;
            runtime.ReadMail(mail);
            runtime.ChooseMail(mail, "accept");
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.IsDiscovered("left"), Is.False);
            Assert.That(runtime.CaseCommandDenial("left", commandId), Is.Not.Null);
            Assert.That(runtime.Execute(answer).Success, Is.True);
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.TerminalConversationActive && runtime.TerminalAwaitingAnswer, Is.True);
            Assert.That(runtime.ConversationProgress(call).stepId, Is.EqualTo("end"));
            Assert.That(runtime.GetTrigger(completed), Is.False);
            Assert.That(runtime.IsDiscovered("after"), Is.False);
            Assert.That(runtime.IsDiscovered("left"), Is.EqualTo(chosen));
            Assert.That(runtime.IsDiscovered("finding"), Is.False);
            if (chosen)
            {
                Assert.That(runtime.LastKnownValue("left", "description").text, Is.EqualTo("Hidden details"));
                Assert.That(runtime.CaseCommandDenial("left", commandId), Is.Null);
                Assert.That(runtime.Execute("left.describe()").Success, Is.True);
                Assert.That(runtime.LastKnownValue("finding", "description").text, Is.EqualTo("Evidence from the command"));
                Assert.That(runtime.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, branch[2].id)), Is.True);
            }
            else Assert.That(runtime.Execute("left.describe()").Success, Is.False);
            Assert.That(runtime.GetTrigger(completed), Is.False);
            Assert.That(runtime.Execute("ok").Success, Is.True);
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.GetTrigger(completed), Is.True);
            Assert.That(runtime.IsDiscovered("after"), Is.True);
            Assert.That(runtime.IsDiscovered("finding"), Is.EqualTo(chosen));
        }

        [Test]
        public void ACommandCreatedDirectlyInParentDoesNotBecomeAConversationMemberOnReload()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            foreach (CaseNode node in branch.Skip(1)) CodeCaseConversationGraph.SetScope(node, "");
            CodeCaseConversationGraph.Upgrade(document);
            Assert.That(branch[0].conversationId, Is.EqualTo("call"));
            Assert.That(branch.Skip(1).All(node => CodeCaseConversationGraph.ExplicitParent(node) &&
                CodeCaseConversationGraph.OwnerId(document, node) == ""), Is.True);
        }

        [Test]
        public void ExportingOneSideOfASharedLegacyBranchKeepsTheOtherOuterNodesInPlace()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            CaseNode other = Add(document, CaseNodeKind.Conversation, "otherCall");
            CaseNode otherStep = Step(document, other, "otherStep", "Second call");
            CaseNode shared = Add(document, CaseNodeKind.All, "shared");
            Wire(document, other, otherStep);
            Wire(document, branch[3], shared);
            Wire(document, otherStep, shared);
            CodeCaseConversationGraph.Upgrade(document);
            Assert.That(CodeCaseConversationGraph.OwnerId(document, shared), Is.Empty);
            var original = CodeCaseGraphLayout.Position(shared);

            CodeCaseConversationGraph.SendToParent(document, "call", new[] { branch[1].id });
            Assert.That(CodeCaseConversationGraph.OwnerId(document, shared), Is.Empty);
            Assert.That(CodeCaseGraphLayout.Position(shared), Is.EqualTo(original));
            Assert.That(CodeCaseConversationGraph.OwnerId(document, otherStep), Is.EqualTo(other.id));
        }

        [Test]
        public void SharedLegacyBranchDoesNotAccidentallyBecomeOwnedByAnArbitraryConversation()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            CaseNode choice = Add(document, CaseNodeKind.MailChoice, "secondChoice");
            CaseNode other = Add(document, CaseNodeKind.Conversation, "secondCall");
            CaseNode step = Step(document, other, "secondStep", "Another witness");
            Wire(document, document.EntryMail, choice); Wire(document, choice, other);
            Wire(document, other, step);
            Wire(document, step, branch[0]);
            var owners = CodeCaseConversationGraph.Owners(document);
            Assert.That(branch.All(node => !owners.ContainsKey(node.id)), Is.True);
            Assert.That(owners["yes"], Is.EqualTo("call"));
            Assert.That(owners[step.id], Is.EqualTo(other.id));
            Assert.That(new CodeCaseCompiler(document).Warnings().Any(warning => warning.Contains("여러 그래프에 걸친")), Is.True);
            branch[0].conversationId = other.id;
            owners = CodeCaseConversationGraph.Owners(document);
            Assert.That(branch.All(node => owners[node.id] == other.id), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TwoCluesCanMergeIntoAThreadCommandAndDeliverItsReportBeforeDisconnecting(bool exported)
        {
            CodeCaseDocument document = BranchCase();
            CaseNode root = document.nodes.Single(node => node.id == "call");
            root.conversationSettings.pauseWorld = false;
            CaseNode yes = document.nodes.Single(node => node.id == "yes");
            CaseNode end = document.nodes.Single(node => node.id == "end");
            end.dialogueStep.answers = new[] { new TerminalAnswer { key = "ok" } };
            document.objects.Add(new CaseObject { id = "topic", schema = "Keyword" });
            CaseNode witness = Add(document, CaseNodeKind.Information, "witnessInfo");
            witness.informationId = "left";
            CaseNode topic = Add(document, CaseNodeKind.Information, "topicInfo");
            topic.informationId = "topic";
            Wire(document, yes, witness); Wire(document, yes, topic);
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            CaseNode command = Add(document, CaseNodeKind.Command, "askWitness");
            command.command = plan.UnlockedCommands(new[] { witness, topic }).Single(candidate =>
                candidate.targetId == "left" && candidate.code == "ask" && candidate.argumentIds.SequenceEqual(new[] { "topic" }));
            Wire(document, witness, command); Wire(document, topic, command);
            CaseNode response = Add(document, CaseNodeKind.Response, "answered");
            response.response.result = Datum.Text("Report");
            response.response.discoveries = new[] { "right" };
            Wire(document, command, response);
            CodeCaseConversationGraph.Upgrade(document);
            Assert.That(new[] { witness, topic, command, response }.All(node => node.conversationId == root.id), Is.True);
            if (exported)
            {
                CodeCaseConversationGraph.SendToParent(document, root.id, new[] { command.id });
                Assert.That(witness.conversationId, Is.EqualTo(root.id));
                Assert.That(topic.conversationId, Is.EqualTo(root.id));
                Assert.That(CodeCaseConversationGraph.ExplicitParent(command), Is.True);
                Assert.That(document.links.Count(link => link.to == command.id), Is.EqualTo(2));
            }
            var runtime = new KernelRuntime();
            runtime.Threads.Add(new ThreadAgent("field"));
            CodeCaseCompiler.Install(runtime, new[] { document });
            string mail = CodeCaseCompiler.MailId(document.id);
            runtime.ReadMail(mail);
            runtime.ChooseMail(mail, "accept");
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.Execute("y").Success, Is.True);
            runtime.AdvanceTerminalConversation(100);
            Assert.That(runtime.TerminalConversationActive && runtime.TerminalAwaitingAnswer, Is.True);
            ExecutionResult result = runtime.Execute("left.ask(topic)");
            Assert.That(result.Success, Is.True, result.Message);
            Assert.That(result.Value.kind, Is.EqualTo(DataKind.Task));
            runtime.Tick(Math.Max(1, command.command.minutes));
            Assert.That(runtime.IsDiscovered("right"), Is.True);
            Assert.That(runtime.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, response.id)), Is.True);
            Assert.That(runtime.TerminalConversationActive, Is.True);
            Assert.That(runtime.GetTrigger(CodeCaseCompiler.ConversationCompletedFlag(document.id, root.id)), Is.False);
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
        public void CopyingABlockAlsoCopiesItsInvestigationNodesAndTheirInternalConnections()
        {
            CodeCaseDocument source = BranchCase(), destination = new CodeCaseDocument { id = "other" };
            CaseNode[] branch = AddInvestigationBranch(source);
            string json = CodeCaseGraphClipboard.Copy(source, new[] { "call" });
            CaseGraphClipboardData data = CodeCaseGraphClipboard.Read(json);
            Assert.That(data.nodes.Length, Is.EqualTo(9));
            Assert.That(data.nodes.All(node => node.id == "call" || node.conversationId == "call"), Is.True);
            Assert.That(branch.All(node => string.IsNullOrEmpty(node.conversationId)), Is.True); // copying does not mutate the source
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, json, 100, 200);
            CaseNode root = paste.Nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode info = paste.Nodes.Single(node => node.title == "witnessInfo");
            CaseNode command = paste.Nodes.Single(node => node.kind == CaseNodeKind.Command);
            CaseNode response = paste.Nodes.Single(node => node.kind == CaseNodeKind.Response);
            CaseNode finding = paste.Nodes.Single(node => node.title == "findingInfo");
            Assert.That(paste.Nodes.All(node => node == root || node.conversationId == root.id), Is.True);
            Assert.That(info.informationId, Is.EqualTo(command.command.targetId));
            Assert.That(command.command.targetId, Is.Not.EqualTo("left"));
            Assert.That(paste.Links.Any(link => link.from == info.id && link.to == command.id), Is.True,
                "The copied information node must connect to the copied command.");
            Assert.That(paste.Links.Any(link => link.from == command.id && link.to == response.id), Is.True,
                "The copied command must connect to the copied response.");
            Assert.That(paste.Links.Any(link => link.from == response.id && link.to == finding.id), Is.True,
                "The copied response must connect to the copied finding.");
            paste.Apply(destination);
            Assert.That(CodeCaseConversationGraph.Members(destination, root.id).Length, Is.EqualTo(8));
            Assert.That(CodeCaseConversationGraph.BuildDefinition(destination, root).steps.Length, Is.EqualTo(4));
        }

        [Test]
        public void CopyingABlockWithAnExportedBranchKeepsTheCommandOnTheParentGraph()
        {
            CodeCaseDocument source = BranchCase(), destination = new CodeCaseDocument { id = "other" };
            CaseNode[] branch = AddInvestigationBranch(source);
            CodeCaseConversationGraph.Upgrade(source);
            CaseNode sourceRoot = source.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CodeCaseGraphLayout.Move(sourceRoot, -130, 245, sourceRoot.id);
            CodeCaseConversationGraph.SendToParent(source, sourceRoot.id, new[] { branch[1].id });
            string json = CodeCaseGraphClipboard.Copy(source, new[] { sourceRoot.id }.Concat(branch.Skip(1).Select(node => node.id)));
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, json, 100, 200);
            CaseNode root = paste.Nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode info = paste.Nodes.Single(node => node.title == "witnessInfo");
            CaseNode command = paste.Nodes.Single(node => node.kind == CaseNodeKind.Command);
            Assert.That(info.conversationId, Is.EqualTo(root.id));
            Assert.That(command.conversationId, Is.Empty);
            Assert.That(CodeCaseConversationGraph.ExplicitParent(command), Is.True);
            Assert.That(root.entryOffsetX, Is.EqualTo(sourceRoot.entryOffsetX));
            Assert.That(root.entryOffsetY, Is.EqualTo(sourceRoot.entryOffsetY));
            Assert.That(paste.Links.Any(link => link.from == info.id && link.to == command.id), Is.True);
            paste.Apply(destination);
            Assert.That(CodeCaseConversationGraph.Members(destination, root.id).Length, Is.EqualTo(5));
            Assert.That(CodeCaseConversationGraph.Upgrade(destination), Is.False);
        }

        [Test]
        public void PastingAnExportedBranchInsideAnotherBlockMakesItsNodesMembersAgain()
        {
            CodeCaseDocument source = BranchCase(), destination = BranchCase();
            destination.id = "destination";
            CaseNode[] branch = AddInvestigationBranch(source);
            CodeCaseConversationGraph.Upgrade(source);
            CodeCaseConversationGraph.SendToParent(source, "call", new[] { branch[1].id });
            string json = CodeCaseGraphClipboard.Copy(source, branch.Skip(1).Select(node => node.id));
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, json, 100, 200, conversationOwnerId: "call");
            Assert.That(paste.Nodes.All(node => !node.keepInParentGraph && node.conversationId == "call"), Is.True);
            paste.Apply(destination);
            Assert.That(CodeCaseConversationGraph.Members(destination, "call").Length, Is.EqualTo(7));
        }

        [Test]
        public void OnlyTheSelectedInvestigationNodesArePastedInsideTheDestinationBlock()
        {
            CodeCaseDocument source = BranchCase(), destination = BranchCase();
            destination.id = "destination";
            CaseNode[] branch = AddInvestigationBranch(source);
            string json = CodeCaseGraphClipboard.Copy(source, branch.Select(node => node.id));
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, json, 300, 500, conversationOwnerId: "call");
            Assert.That(paste.Nodes.Length, Is.EqualTo(4));
            Assert.That(paste.Nodes.All(node => node.conversationId == "call"), Is.True);
            Assert.That(paste.Links.Length, Is.EqualTo(3));
            Assert.That(paste.Links.All(link => paste.Nodes.Any(node => node.id == link.from) && paste.Nodes.Any(node => node.id == link.to)), Is.True);
            paste.Apply(destination);
            Assert.That(CodeCaseConversationGraph.Members(destination, "call").Length, Is.EqualTo(8));
        }

        [Test]
        public void PastingCannotReuseACommandAcrossConversationBoundaries()
        {
            CodeCaseDocument document = BranchCase();
            CaseNode[] branch = AddInvestigationBranch(document);
            string json = CodeCaseGraphClipboard.Copy(document, branch.Select(node => node.id));
            int count = document.nodes.Count;
            Assert.That(() => CodeCaseGraphClipboard.PreparePaste(document, json, 100, 100),
                Throws.TypeOf<CommandException>().With.Message.Contains("다른 그래프"));
            Assert.That(document.nodes.Count, Is.EqualTo(count));
            CaseGraphPaste sameScope = CodeCaseGraphClipboard.PreparePaste(document, json, 100, 100, conversationOwnerId: "call");
            Assert.That(sameScope.ReusedCommands, Is.EqualTo(1));
            Assert.That(sameScope.Nodes.All(node => node.conversationId == "call"), Is.True);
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
            Assert.That(rebuilt.keepEndScreen, Is.True);
            Assert.That(rebuilt.unlockCommandsByStep, Is.True);
            Assert.That(rebuilt.steps.Select(step => step.id), Is.EqualTo(source.steps.Select(step => step.id)));
            Assert.That(rebuilt.steps.SelectMany(step => step.lines).Select(line => line.textKey),
                Is.EqualTo(source.steps.SelectMany(step => step.lines).Select(line => line.textKey)));
            Assert.That(rebuilt.steps.Select(step => step.goal.kind), Is.EqualTo(source.steps.Select(step => step.goal.kind)));
            Assert.That(rebuilt.steps.SelectMany(step => step.previousIds), Is.EqualTo(source.steps.SelectMany(step => step.previousIds)));
            Assert.That(rebuilt.onComplete.triggers.Single().id, Is.EqualTo("terminal.onboarding.complete"));
            CodeCaseGraphLayout.Move(root, 120, -85, root.id);
            CaseNode first = draft.nodes.Single(node => node.id == rebuilt.EntryStep.id);
            CodeCaseGraphLayout.Move(first, 30, 90, root.id);
            first.editorWidth = 450;
            asset.editorLayout = CodeCaseGraphLayout.Capture(draft);
            CodeCaseDocument reopened = CodeCaseConversationGraph.CreateDraft(rebuilt, "Tutorial", asset.editorLayout);
            CaseNode reopenedRoot = reopened.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode reopenedFirst = reopened.nodes.Single(node => node.id == first.id);
            Assert.That(CodeCaseGraphLayout.Position(reopenedRoot, reopenedRoot.id), Is.EqualTo(CodeCaseGraphLayout.Position(root, root.id)));
            Assert.That(CodeCaseGraphLayout.Position(reopenedFirst), Is.EqualTo(CodeCaseGraphLayout.Position(first)));
            Assert.That(reopenedFirst.editorWidth, Is.EqualTo(450f));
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
