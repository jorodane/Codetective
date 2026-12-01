using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Authoring
{
    public sealed class CodeCaseTests
    {
        private static CaseNode Add(CodeCaseDocument document, CaseNodeKind kind, string id)
        {
            var node = new CaseNode { id = id, kind = kind, title = id };
            document.nodes.Add(node);
            return node;
        }

        private static void Wire(CodeCaseDocument document, string from, string to) =>
            document.links.Add(new CaseLink { from = from, to = to });

        private static CaseNode Command(CodeCaseDocument document, string id, bool dispatch = false)
        {
            CaseNode node = Add(document, CaseNodeKind.Command, id);
            node.command.targetId = "caseDesk";
            node.command.code = id;
            node.command.dispatchToThread = dispatch;
            Add(document, CaseNodeKind.Response, id + "Response").response.result = Datum.Text(id);
            Wire(document, id, id + "Response");
            return node;
        }

        private static CodeCaseDocument Draft()
        {
            var document = new CodeCaseDocument { version = 1, id = "testCase" };
            document.objects.Add(new CaseObject { id = "caseDesk", label = "Desk", schema = "Place", knownAtStart = true });
            return document;
        }

        private static KernelRuntime Play(CodeCaseDocument document)
        {
            KernelRuntime runtime = ClinicScenario.Create();
            CodeCaseCompiler.Install(runtime, new[] { document });
            return runtime;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MergeAllowsEitherEvidencePathAndThreadUnlocksOnReport(bool useThread)
        {
            CodeCaseDocument document = Draft();
            Command(document, "readRegister");
            Command(document, "askWitness", true);
            Command(document, "readPhoto");
            Command(document, "compareRecords");
            Add(document, CaseNodeKind.Any, "firsthand");
            Add(document, CaseNodeKind.All, "enough");
            Add(document, CaseNodeKind.Outcome, "resolved").outcome.triggers = new[] { new TriggerValue { id = "nextCase.ready", value = true } };
            Wire(document, "askWitnessResponse", "firsthand");
            Wire(document, "readPhotoResponse", "firsthand");
            Wire(document, "readRegisterResponse", "enough");
            Wire(document, "firsthand", "enough");
            Wire(document, "enough", "compareRecords");
            Wire(document, "compareRecordsResponse", "resolved");

            KernelRuntime runtime = Play(document);
            if (useThread)
            {
                Assert.That(runtime.Execute("caseDesk.askWitness()").Value.kind, Is.EqualTo(DataKind.Task));
                Assert.That(runtime.Execute("caseDesk.readRegister()").Success, Is.True);
                Assert.That(runtime.Complete("caseDesk.compare").Count, Is.Zero);
                runtime.Tick(1);
            }
            else
            {
                Assert.That(runtime.Execute("caseDesk.readPhoto()").Success, Is.True);
                Assert.That(runtime.Execute("caseDesk.compareRecords()").Success, Is.False);
                Assert.That(runtime.Execute("caseDesk.readRegister()").Success, Is.True);
            }

            Assert.That(runtime.Complete("caseDesk.compare").Single().Replacement, Is.EqualTo("caseDesk.compareRecords()"));
            Assert.That(runtime.Execute("caseDesk.compareRecords()").Success, Is.True);
            Assert.That(runtime.GetTrigger("case.testCase.resolved"), Is.True);
            Assert.That(runtime.GetTrigger("nextCase.ready"), Is.True);
        }

        [Test]
        public void CaseNodeIdentityAndResponseHistorySurviveACommandRename()
        {
            CodeCaseDocument document = Draft();
            CaseNode query = Command(document, "query");
            CaseNode alternate = Add(document, CaseNodeKind.Response, "amended");
            alternate.response.result = Datum.Text("Amended");
            alternate.priority = 1;
            CaseNode change = Add(document, CaseNodeKind.Condition, "hasAmendment");
            change.condition.kind = CaseCheckKind.Flag;
            change.condition.subject = "amended";
            Wire(document, query.id, alternate.id);
            Wire(document, change.id, alternate.id);

            KernelRuntime runtime = Play(document);
            Assert.That(runtime.Execute("caseDesk.query()").Message, Is.EqualTo("query"));
            runtime.SetTrigger("amended", true);
            Assert.That(runtime.IsCompletedCommand("caseDesk.query()"), Is.False);
            Assert.That(runtime.Execute("caseDesk.query()").Message, Is.EqualTo("Amended"));
            KernelSnapshot saved = runtime.Capture();

            query.command.code = "askAgain";
            KernelRuntime restored = Play(document);
            restored.Restore(saved);
            Assert.That(restored.IsCompletedCommand("caseDesk.askAgain()"), Is.True);
            Assert.That(restored.Complete("caseDesk.query"), Is.Empty);
            restored.SetTrigger("amended", false);
            Assert.That(restored.IsCompletedCommand("caseDesk.askAgain()"), Is.True);
        }

        [Test]
        public void DeferredEffectsAndTruthChangesSurviveAnInFlightSave()
        {
            CodeCaseDocument document = Draft();
            document.objects.Add(new CaseObject { id = "caseEvidence", schema = "Document", knownAtStart = true });
            Command(document, "withdrawRecord", true);
            CaseResponse response = document.nodes.Single(node => node.id == "withdrawRecordResponse").response;
            response.writes = new[] { new OperationFieldWrite { Field = "description", TargetEntityId = "caseEvidence", Value = Datum.Text("Withdrawn") } };
            response.onReport.withdrawEvidence = new[] { "caseEvidence" };
            response.onReport.releaseReferences = new[] { "recordRef" };

            KernelRuntime runtime = Play(document);
            runtime.CollectEvidence(runtime.Reference(runtime.Entity("caseEvidence")));
            runtime.ReferenceEvidence("caseEvidence", "recordRef");
            Assert.That(runtime.SaveProtocol("protocol slow() { caseDesk.withdrawRecord(); return caseDesk.look(); }").Success, Is.True);
            Assert.That(runtime.Execute("thread01.run(slow)").Success, Is.True);
            runtime.Tick(1);
            Assert.That(runtime.Entity("caseEvidence").GetValue("description").text, Is.EqualTo("Withdrawn"));
            Assert.That(runtime.Evidence.Any(item => item.Id == "caseEvidence"), Is.True);

            KernelRuntime loaded = Play(document);
            loaded.Restore(runtime.Capture());
            loaded.Tick(1);
            Assert.That(loaded.Evidence.Any(item => item.Id == "caseEvidence"), Is.False);
            Assert.That(loaded.Data.ContainsKey("recordRef"), Is.False);
            Assert.That(loaded.World.Find("caseEvidence").GetValue("description").text, Is.EqualTo("Withdrawn"));
        }

        [Test]
        public void ObservedAndWorldFieldConditionsCanChangeAtDifferentTimes()
        {
            CodeCaseDocument document = Draft();
            Command(document, "publishReport");
            foreach (CaseCheckKind kind in new[] { CaseCheckKind.WorldField, CaseCheckKind.Observation })
            {
                CaseNode gate = Add(document, CaseNodeKind.Condition, kind.ToString());
                gate.condition.kind = kind;
                gate.condition.subject = "caseDesk";
                gate.condition.field = "description";
                gate.condition.expected = Datum.Text("Confirmed");
                Wire(document, gate.id, "publishReport");
            }

            KernelRuntime runtime = Play(document);
            runtime.Entity("caseDesk").SetValue("description", Datum.Text("Confirmed"));
            Assert.That(runtime.CaseCommandDenial("caseDesk", "testCase.publishReport"), Is.Not.Null);
            runtime.Observe(new ObservationDefinition { subjectId = "caseDesk", field = "description", useCurrentField = true });
            Assert.That(runtime.CaseCommandDenial("caseDesk", "testCase.publishReport"), Is.Null);
            Assert.That(runtime.Execute("caseDesk.publishReport()").Success, Is.True);
        }

        [Test]
        public void StructuralCyclesAndBrokenWiresAreDiagnosed()
        {
            CodeCaseDocument document = Draft();
            Add(document, CaseNodeKind.Any, "a");
            Add(document, CaseNodeKind.All, "b");
            Wire(document, "a", "b");
            Wire(document, "b", "a");
            Assert.That(() => new CodeCaseCompiler(document), Throws.TypeOf<CommandException>().With.Message.Contains("순환"));
            document.links[0].from = "removed";
            Assert.That(() => new CodeCaseCompiler(document), Throws.TypeOf<CommandException>().With.Message.Contains("연결"));
        }

        private static CodeCaseDocument MailCase()
        {
            var document = new CodeCaseDocument { version = 1, id = "mailCase" };
            document.objects.AddRange(new[]
            {
                new CaseObject { id = "witness", schema = "Person" },
                new CaseObject { id = "victimTopic", schema = "Keyword" },
                new CaseObject { id = "otherTopic", schema = "Keyword" },
                new CaseObject { id = "testimony", schema = "Statement" },
                new CaseObject { id = "record", schema = "Document" }
            });
            Add(document, CaseNodeKind.Mail, "mail");
            foreach (string id in document.objects.Select(item => item.id))
                Add(document, CaseNodeKind.Information, id).informationId = id;
            Wire(document, "mail", "witness");
            Wire(document, "mail", "victimTopic");
            Wire(document, "askVictim", "testimony");
            Wire(document, "readReport", "record");
            Wire(document, "readReport", "otherTopic");
            Add(document, CaseNodeKind.All, "bothReports");
            Wire(document, "testimony", "bothReports");
            Wire(document, "record", "bothReports");
            return document;
        }

        private static CaseNode Grant(CodeCaseDocument document, string id, string gate, string owner, string signature, bool thread = false)
        {
            CaseNode grant = Add(document, CaseNodeKind.Command, id);
            grant.command = new CaseCommand { targetId = owner, templateKey = signature, dispatchToThread = thread };
            Wire(document, gate, id);
            return grant;
        }

        private static void Bind(CodeCaseDocument document, string grant, string response, params string[] arguments)
        {
            CaseNode node = Add(document, CaseNodeKind.Response, response);
            node.response.argumentIds = arguments;
            node.response.result = Datum.Text(response);
            Wire(document, grant, response);
        }

        [Test]
        public void EditorProjectsTypedBranchesFromDiscoveriesWithoutInventingActions()
        {
            CodeCaseDocument document = MailCase();
            var catalog = new KernelRuntime();
            CaseNode ask = Grant(document, "ask", "witness", "witness", "ask(Keyword:)");
            var before = new CodeCaseBranchPlan(document, catalog);
            Assert.That(before.Candidates(ask).Select(args => args.Single()), Is.EqualTo(new[] { "victimTopic" }));
            Assert.That(before.KnownAt(document.EntryMail).Select(item => item.id), Is.EquivalentTo(new[] { "witness", "victimTopic" }));
            Assert.That(before.IsReachable(document.nodes.Single(node => node.id == "bothReports")), Is.False);

            Bind(document, ask.id, "askVictim", "victimTopic");
            Grant(document, "look", "witness", "witness", "look()");
            Bind(document, "look", "readReport");
            var after = new CodeCaseBranchPlan(document, catalog);
            Assert.That(after.Candidates(ask).Select(args => args.Single()), Is.EqualTo(new[] { "otherTopic" }));
            Assert.That(after.IsReachable(document.nodes.Single(node => node.id == "bothReports")), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MailAndSpecificBindingsGateActualCommandsAndBothReportsConverge(bool askFirst)
        {
            CodeCaseDocument document = MailCase();
            Grant(document, "ask", "witness", "witness", "ask(Keyword:)", thread: true);
            Bind(document, "ask", "askVictim", "victimTopic");
            Grant(document, "look", "witness", "witness", "look()");
            Bind(document, "look", "readReport");
            Grant(document, "compare", "bothReports", "record", "describe()");
            Bind(document, "compare", "compared");
            Add(document, CaseNodeKind.Outcome, "solved");
            Wire(document, "compared", "solved");

            KernelRuntime runtime = Play(document);
            string mailId = CodeCaseCompiler.MailId(document.id);
            Assert.That(runtime.Inbox(Mailbox.Kernel).Any(mail => mail.id == mailId), Is.True);
            Assert.That(runtime.IsDiscovered("witness"), Is.False);
            Assert.That(runtime.Execute("witness.ask(victimTopic)").Success, Is.False);
            runtime.ReadMail(mailId);
            Assert.That(runtime.IsDiscovered("witness") && runtime.IsDiscovered("victimTopic"), Is.True);
            Assert.That(runtime.IsDiscovered("record") || runtime.IsDiscovered("testimony"), Is.False);
            Assert.That(runtime.Execute("witness.describe()").Success, Is.False);
            Assert.That(runtime.Complete("witness.ask(").Select(candidate => candidate.Replacement), Is.EqualTo(new[] { "witness.ask(victimTopic" }));

            if (askFirst)
            {
                Assert.That(runtime.Execute("witness.ask(victimTopic)").Value.kind, Is.EqualTo(DataKind.Task));
                Assert.That(runtime.IsDiscovered("testimony"), Is.False);
                runtime.Tick(1);
                Assert.That(runtime.IsDiscovered("testimony"), Is.True);
                Assert.That(runtime.Execute("record.describe()").Success, Is.False);
                Assert.That(runtime.Execute("witness.look()").Success, Is.True);
            }
            else
            {
                Assert.That(runtime.Execute("witness.look()").Success, Is.True);
                Assert.That(runtime.IsDiscovered("otherTopic"), Is.True);
                Assert.That(runtime.Complete("witness.ask(other").Count, Is.Zero);
                Assert.That(runtime.Execute("witness.ask(otherTopic)").Success, Is.False);
                Assert.That(runtime.Execute("record.describe()").Success, Is.False);
                Assert.That(runtime.Execute("witness.ask(victimTopic)").Value.kind, Is.EqualTo(DataKind.Task));
                Assert.That(runtime.Execute("record.describe()").Success, Is.False);
                runtime.Tick(1);
            }

            Assert.That(runtime.Execute("record.describe()").Success, Is.True);
            Assert.That(runtime.GetTrigger("case.mailCase.outcome.solved"), Is.True);
        }

        [Test]
        public void MultiArgumentCompletionKeepsExactTuplesAfterRestoringASave()
        {
            var document = new CodeCaseDocument { version = 1, id = "boundCase" };
            Add(document, CaseNodeKind.Mail, "mail");
            foreach (string id in new[] { "witness", "office", "station" })
            {
                document.objects.Add(new CaseObject { id = id, schema = id == "witness" ? "Person" : "Place" });
                Add(document, CaseNodeKind.Information, id).informationId = id;
                Wire(document, "mail", id);
            }
            string signature = BuiltinSchemas.Create().Require("Person").EffectiveOperations
                .Single(operation => operation.Code == "checkRelationship" && operation.Parameters.Length == 2).Key;
            Grant(document, "compare", "witness", "witness", signature);
            Bind(document, "compare", "officeStation", "office", "station");
            Bind(document, "compare", "stationOffice", "station", "office");

            KernelRuntime original = Play(document);
            original.ReadMail(CodeCaseCompiler.MailId(document.id));
            Assert.That(original.Execute("witness.checkRelationship(office, station)").Success, Is.True);
            KernelRuntime restored = Play(document);
            restored.Restore(original.Capture());

            string witness = CommandObjectReference.Write("witness");
            string office = CommandObjectReference.Write("office");
            string station = CommandObjectReference.Write("station");
            string input = witness + ".checkRelationship(" + office + ", ";
            Assert.That(restored.Complete(input, linkObjects: true).Single().Replacement, Is.EqualTo(input + station));
            Assert.That(restored.Complete(input, linkObjects: true).Single().PreviouslyCompleted, Is.True);
            Assert.That(restored.Execute("witness.checkRelationship(office, office)").Success, Is.False);
            Assert.That(restored.Execute("witness.describe()").Success, Is.False);
        }

        private static CodeCaseDocument CaseWithConversation()
        {
            var document = new CodeCaseDocument { id = "actionFlow" };
            Add(document, CaseNodeKind.Mail, "mail");
            Add(document, CaseNodeKind.MailChoice, "connect").title = "신고자 연결";
            Add(document, CaseNodeKind.MailChoice, "decline").title = "연결하지 않기";
            Add(document, CaseNodeKind.Conversation, "call").contactId = "sourceWitness";
            Wire(document, "mail", "connect");
            Wire(document, "mail", "decline");
            Wire(document, "connect", "call");
            Add(document, CaseNodeKind.Dialogue, "intro").dialogue.text = "제가 신고했습니다.";
            Add(document, CaseNodeKind.Dialogue, "account").dialogue.text = "Victor Hale를 마지막으로 본 곳을 말씀드리겠습니다.";
            Wire(document, "call", "intro");
            Wire(document, "intro", "account");
            AddDelivery("sourceWitness", "Person", "intro");
            AddDelivery("initialTopic", "Keyword", "account");
            return document;

            void AddDelivery(string objectId, string schema, string source)
            {
                document.objects.Add(new CaseObject { id = objectId, schema = schema, label = objectId });
                Add(document, CaseNodeKind.Information, objectId).informationId = objectId;
                Wire(document, source, objectId);
            }
        }

        [Test]
        public void ACaseMailButtonStartsItsWiredConversationAndLinesDeliverIndividually()
        {
            CodeCaseDocument document = CaseWithConversation();
            KernelRuntime runtime = Play(document);
            string mail = CodeCaseCompiler.MailId(document.id);
            string conversation = CodeCaseCompiler.ConversationId(document.id, "call");
            Assert.That(runtime.Inbox(Mailbox.Kernel).Single(entry => entry.id == mail).choices.Select(choice => choice.label),
                Is.EqualTo(new[] { "신고자 연결", "연결하지 않기" }));
            Assert.That(runtime.MailChoiceDenial(mail, "connect"), Is.Not.Null);
            runtime.ReadMail(mail);
            Assert.That(runtime.TryPlaceTerminalCall(conversation), Is.False);
            Assert.That(runtime.IsDiscovered("sourceWitness"), Is.False);
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition
            {
                id = "otherCall", steps = new[] { new TerminalConversationStep { id = "line", lines = new[] { new TerminalDialogueLine { text = "다른 연결" } } } }
            });
            runtime.StartTerminalConversation("otherCall");
            Assert.That(() => runtime.ChooseMail(mail, "connect"), Throws.TypeOf<CommandException>());
            Assert.That(runtime.SelectedMailChoice(mail), Is.Null);
            runtime.AdvanceTerminalConversation(30);
            runtime.ChooseMail(mail, "connect");
            Assert.That(runtime.TerminalConversationId, Is.EqualTo(conversation));
            Assert.That(runtime.IsDiscovered("sourceWitness"), Is.False);

            KernelRuntime restored = Play(document);
            restored.Restore(runtime.Capture());
            restored.AdvanceTerminalConversation(30);
            Assert.That(restored.IsDiscovered("sourceWitness"), Is.False);
            Assert.That(restored.ContinueTerminalLine(), Is.True);
            Assert.That(restored.IsDiscovered("sourceWitness"), Is.True);
            Assert.That(restored.IsDiscovered("initialTopic"), Is.False);
            restored.AdvanceTerminalConversation(30);
            Assert.That(restored.IsDiscovered("initialTopic"), Is.True);

            KernelRuntime declined = Play(document);
            declined.ReadMail(mail);
            declined.ChooseMail(mail, "decline");
            Assert.That(declined.TryPlaceTerminalCall(conversation), Is.False);
            Assert.That(declined.IsDiscovered("sourceWitness"), Is.False);
        }

        [Test]
        public void ACaseMailButtonAndItsRecordedReplyUseTheCurrentTranslation()
        {
            CodeCaseDocument document = CaseWithConversation();
            CaseNode decline = document.nodes.Single(node => node.id == "decline");
            decline.title = "";
            decline.titleKey = "test.mail.decline";
            document.objects.Single(item => item.id == "sourceWitness").labelKey = "test.witness";
            document.translations = new[]
            {
                new TextTranslation { key = decline.titleKey, language = "ko", text = "나중에 연결" },
                new TextTranslation { key = decline.titleKey, language = "en", text = "Call later" },
                new TextTranslation { key = "test.witness", language = "ko", text = "신고자" }
            };
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.Label("sourceWitness"), Is.EqualTo("신고자"));
            Assert.That(plan.Text(decline.titleKey, decline.DisplayName), Is.EqualTo("나중에 연결"));

            KernelRuntime runtime = Play(document);
            string mail = CodeCaseCompiler.MailId(document.id);
            MailChoice choice = runtime.Inbox(Mailbox.Kernel).Single(entry => entry.id == mail).choices.Single(item => item.id == decline.id);
            Assert.That(runtime.MailChoiceLabel(choice), Is.EqualTo("나중에 연결"));
            runtime.ReadMail(mail);
            runtime.ChooseMail(mail, choice.id);
            runtime.DisplayLanguage = "en";
            Assert.That(runtime.MailChoiceLabel(choice), Is.EqualTo("Call later"));
            Assert.That(runtime.SelectedMailChoiceLabel(mail), Is.EqualTo("Call later"));
        }

        [Test]
        public void TwoIndependentDiscoveriesCanConnectDirectlyToOneTypedCommand()
        {
            CodeCaseDocument document = CaseWithConversation();
            CaseNode witness = document.nodes.Single(node => node.id == "sourceWitness");
            CaseNode topic = document.nodes.Single(node => node.id == "initialTopic");
            document.objects.Add(new CaseObject { id = "searchRoom", schema = "Place", knownAtStart = true });
            Grant(document, "search", "mail", "searchRoom", "look()");
            Bind(document, "search", "searchReport");
            document.links.Single(link => link.to == topic.id).from = "searchReport";
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.UnlockedCommands(witness).Any(command => command.code == "ask"), Is.False);
            Assert.That(plan.UnlockedCommands(topic).Any(command => command.code == "ask"), Is.False);
            CaseCommand ask = plan.UnlockedCommands(new[] { witness, topic }).Single(command => command.code == "ask");
            Assert.That(ask.argumentIds, Is.EqualTo(new[] { topic.id }));
            Add(document, CaseNodeKind.Command, "askBoth").command = ask;
            Wire(document, topic.id, "askBoth");
            Wire(document, witness.id, "askBoth");
            Bind(document, "askBoth", "answered");

            KernelRuntime runtime = Play(document);
            string mail = CodeCaseCompiler.MailId(document.id);
            runtime.ReadMail(mail);
            Assert.That(runtime.CaseCommandDenial(witness.id, "actionFlow.askBoth"), Is.Not.Null);
            runtime.ChooseMail(mail, "connect");
            runtime.AdvanceTerminalConversation(30);
            runtime.ContinueTerminalLine();
            Assert.That(runtime.CaseCommandDenial(witness.id, "actionFlow.askBoth"), Is.Not.Null);
            runtime.AdvanceTerminalConversation(30);
            Assert.That(runtime.Execute("searchRoom.look()").Value.kind, Is.EqualTo(DataKind.Task));
            runtime.Tick(1);
            Assert.That(runtime.CaseCommandDenial(witness.id, "actionFlow.askBoth"), Is.Null);
        }

        [Test]
        public void ADiscoveryGeneratesExactCommandsAndAReportCanUnlockAnotherArgument()
        {
            CodeCaseDocument document = CaseWithConversation();
            CaseNode witnessInfo = document.nodes.Single(node => node.id == "sourceWitness");
            CaseNode topicInfo = document.nodes.Single(node => node.id == "initialTopic");
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.UnlockedCommands(witnessInfo).Any(command => command.code == "ask"), Is.False);
            CaseCommand ask = plan.UnlockedCommands(topicInfo).Single(command => command.code == "ask");
            Assert.That(ask.targetId, Is.EqualTo("sourceWitness"));
            Assert.That(ask.argumentIds, Is.EqualTo(new[] { "initialTopic" }));
            Add(document, CaseNodeKind.Command, "askInitial").command = ask;
            Wire(document, "initialTopic", "askInitial");
            Bind(document, "askInitial", "answered");
            document.objects.Add(new CaseObject { id = "followupTopic", schema = "Keyword" });
            CaseNode followup = Add(document, CaseNodeKind.Information, "followup");
            followup.informationId = "followupTopic";
            Wire(document, "answered", "followup");

            plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            CaseCommand next = plan.UnlockedCommands(followup).Single(command => command.code == "ask");
            Assert.That(next.argumentIds, Is.EqualTo(new[] { "followupTopic" }));
            Add(document, CaseNodeKind.Command, "askFollowup").command = next;
            Wire(document, "followup", "askFollowup");
            Bind(document, "askFollowup", "clarified");

            KernelRuntime runtime = Play(document);
            string mail = CodeCaseCompiler.MailId(document.id);
            runtime.ReadMail(mail);
            runtime.ChooseMail(mail, "connect");
            runtime.AdvanceTerminalConversation(30);
            runtime.ContinueTerminalLine();
            runtime.AdvanceTerminalConversation(30);
            Assert.That(runtime.CaseCommandDenial("sourceWitness", "actionFlow.askInitial"), Is.Null);
            Assert.That(runtime.CaseCommandDenial("sourceWitness", "actionFlow.askFollowup"), Is.Not.Null);
            // Knowing a topic through another source does not deliver the report connected to this branch.
            runtime.Discover("followupTopic", "other report");
            Assert.That(runtime.Execute("sourceWitness.ask(followupTopic)").Success, Is.False);
            Assert.That(runtime.Execute("reporter = sourceWitness").Success, Is.True);
            Assert.That(runtime.Execute("topic = initialTopic").Success, Is.True);
            Assert.That(runtime.Execute("reporter.ask(topic)").Value.kind, Is.EqualTo(DataKind.Task));
            runtime.Tick(1);
            Assert.That(runtime.CaseCommandDenial("sourceWitness", "actionFlow.askFollowup"), Is.Null);
            Assert.That(runtime.Execute("reporter.ask(followupTopic)").Value.kind, Is.EqualTo(DataKind.Task));
            runtime.Tick(1);
            Assert.That(runtime.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, "clarified")), Is.True);
        }

#if UNITY_EDITOR
        [Test]
        public void DraftImportsAsAnAssetAndRunsInAScenario()
        {
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<CodeCaseAsset>("Assets/1_Core/Story/Cases/Case01Draft.codecase");
            Assert.That(asset, Is.Not.Null);
            var scenario = UnityEngine.ScriptableObject.CreateInstance<KernelScenarioDefinition>();
            try
            {
                scenario.cases = new[] { asset };
                KernelRuntime runtime = scenario.CreateRuntime();
                Assert.That(runtime.IsDiscovered("draftReporter"), Is.False);
                string mail = CodeCaseCompiler.MailId("case01_editor_draft");
                runtime.ReadMail(mail);
                Assert.That(runtime.IsDiscovered("draftReporter"), Is.False);
                runtime.ChooseMail(mail, "callReporter");
                runtime.AdvanceTerminalConversation(30);
                runtime.ContinueTerminalLine();
                runtime.AdvanceTerminalConversation(30);
                Assert.That(runtime.Execute("draftReporter.살펴보기()").Success, Is.True);
                runtime.Tick(1);
                Assert.That(runtime.Execute("draftAccessLog.설명보기()").Success, Is.False);
                Assert.That(runtime.Execute("draftReporter.질문하기(draftVictimTopic)").Value.kind, Is.EqualTo(DataKind.Task));
                runtime.Tick(1);
                Assert.That(runtime.Execute("draftAccessLog.설명보기()").Success, Is.True);
                Assert.That(runtime.GetTrigger("case01_editor_draft.discrepancy_confirmed"), Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(scenario); }
        }
#endif
    }
}
