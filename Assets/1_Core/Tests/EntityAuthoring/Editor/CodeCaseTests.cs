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

        private static CaseNode Reveal(CodeCaseDocument document, string nodeId, string source, string subject, params string[] fields)
        {
            CaseNode node = Add(document, CaseNodeKind.Information, nodeId);
            node.informationId = subject;
            node.informationFields = fields;
            Wire(document, source, nodeId);
            return node;
        }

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
        public void UnorderedComparisonSharesGatesEffectsHistoryAndAuthoringIdentity()
        {
            var document = new CodeCaseDocument { id = "deskFiles" };
            Add(document, CaseNodeKind.Mail, "mail");
            foreach (string id in new[] { "docket", "ledger" })
            {
                document.objects.Add(new CaseObject { id = id, schema = "Document", knownAtStart = true });
                Reveal(document, "info" + id, "mail", id);
            }
            CaseNode source = document.nodes.Single(n => n.id == "infodocket");
            CaseNode compare = Grant(document, "match", source.id, "docket", "compare(Document:)");
            compare.command.argumentIds = new[] { "ledger" };
            Bind(document, compare.id, "receipt");
            var revision = Add(document, CaseNodeKind.Condition, "revision");
            revision.condition.subject = "corrected";
            Bind(document, compare.id, "amendment");
            document.nodes.Single(n => n.id == "amendment").priority = 1;
            Wire(document, revision.id, "amendment");
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.UnlockedCommands(source).Count(c => c.code == "compare"), Is.EqualTo(1));
            compare.command.unordered = true;
            var both = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(both.UnlockedCommands(source).Any(c => c.code == "compare"), Is.False);
            Assert.That(both.UncreatedBranchCount(source), Is.EqualTo(plan.UncreatedBranchCount(source) - 1));
            var runtime = Play(document);
            Assert.That(runtime.Execute("ledger.compare(docket)").Success, Is.False);
            runtime.ReadMail(CodeCaseCompiler.MailId(document.id));
            Assert.That(runtime.CaseCommandDenial("ledger", "deskFiles.match"), Is.Null);
            Assert.That(runtime.Complete("ledger.comp").Any(c => c.Replacement.Contains("compare")), Is.True);
            var sent = runtime.Execute("ledger.compare(docket)");
            Assert.That(sent.Success, Is.True, sent.Message);
            runtime.Tick(2);
            Assert.That(runtime.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, "receipt")), Is.True);
            Assert.That(runtime.IsCompletedCommand("docket.compare(ledger)"), Is.True);
            var restored = Play(document);
            restored.Restore(runtime.Capture());
            Assert.That(restored.IsCompletedCommand("ledger.compare(docket)"), Is.True);
            restored.SetTrigger("corrected", true);
            Assert.That(restored.IsCompletedCommand("ledger.compare(docket)"), Is.False);
            Assert.That(restored.IsCompletedCommand("docket.compare(ledger)"), Is.False);
            Assert.That(restored.Execute("docket.compare(ledger)").Success, Is.True);
            restored.Tick(2);
            Assert.That(restored.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, "amendment")), Is.True);
            Assert.That(restored.IsCompletedCommand("ledger.compare(docket)"), Is.True);

            var reverse = Grant(document, "back", source.id, "ledger", "compare(Document:)");
            reverse.command.argumentIds = new[] { "docket" };
            Bind(document, reverse.id, "otherReceipt");
            Assert.Throws<CommandException>(() => new CodeCaseCompiler(document));
            compare.command.unordered = false;
            Assert.DoesNotThrow(() => new CodeCaseCompiler(document));
            compare.command.templateKey = "present(Document:)";
            compare.command.unordered = true;
            Assert.Throws<CommandException>(() => new CodeCaseCompiler(document));
        }

        [Test]
        public void EditorProjectsTypedBranchesFromDiscoveriesWithoutInventingActions()
        {
            CodeCaseDocument document = MailCase();
            var catalog = new KernelRuntime();
            CaseNode ask = Grant(document, "ask", "witness", "witness", "ask(Keyword:)");
            var before = new CodeCaseBranchPlan(document, catalog);
            Assert.That(before.Candidates(ask).Select(args => args.Single()), Is.EqualTo(new[] { "victimTopic" }));
            Assert.That(before.UncreatedBranchCount(ask), Is.EqualTo(new System.Numerics.BigInteger(1)));
            Assert.That(before.KnownAt(document.EntryMail).Select(item => item.id), Is.EquivalentTo(new[] { "witness", "victimTopic" }));
            Assert.That(before.IsReachable(document.nodes.Single(node => node.id == "bothReports")), Is.False);

            Bind(document, ask.id, "askVictim", "victimTopic");
            Grant(document, "look", "witness", "witness", "look()");
            Bind(document, "look", "readReport");
            var after = new CodeCaseBranchPlan(document, catalog);
            Assert.That(after.Candidates(ask).Select(args => args.Single()), Is.EqualTo(new[] { "otherTopic" }));
            Assert.That(after.UncreatedBranchCount(ask), Is.EqualTo(new System.Numerics.BigInteger(1)));
            Assert.That(after.IsReachable(document.nodes.Single(node => node.id == "bothReports")), Is.True);
        }

        [Test]
        public void EditorOffersInputAndReferenceInEitherOrderAndBudgetsBothFiles()
        {
            var document = CaseWithConversation();
            CaseNode File(string id, int kb, bool program = false)
            {
                document.objects.Add(new CaseObject { id = id, label = id, schema = program ? "Program" : "DigitalFile",
                    diskKB = kb, scratchKB = program ? 200 : 0 });
                return Reveal(document, "info" + id, "intro", id);
            }
            var tool = File("compareTool", 240, true);
            var primary = File("source", 600);
            var catalog = new KernelRuntime();
            var oneFile = new CodeCaseBranchPlan(document, catalog);
            var single = oneFile.UnlockedCommands(new[] { tool, primary }).Single(c => c.code == "run");
            Assert.That(single.argumentIds, Is.EqualTo(new[] { "source" }));
            var reference = File("control", 600);
            var plan = new CodeCaseBranchPlan(document, catalog);
            var sources = new[] { tool, primary, reference };
            var pairs = plan.UnlockedCommands(sources).Where(c => c.code == "run").ToArray();
            Assert.That(pairs.Select(c => string.Join("/", c.argumentIds)), Is.EquivalentTo(new[] { "source/control", "control/source" }));
            var command = Add(document, CaseNodeKind.Command, "comparePair");
            command.command = pairs.Single(c => c.argumentIds[0] == "source");
            foreach (var info in sources) Wire(document, info.id, command.id);
            Add(document, CaseNodeKind.Response, "analysis").response.result = Datum.Text("대조 완료");
            Wire(document, command.id, "analysis");
            CodeCaseCompiler.Install(new KernelRuntime(), new[] { document });
            command.command.workRamKB = KernelRuntime.RamCapacityKB - 240;
            CodeCaseCompiler.Install(new KernelRuntime(), new[] { document });
            command.command.workRamKB++;
            Assert.Throws<CommandException>(() => CodeCaseCompiler.Install(new KernelRuntime(), new[] { document }));
            command.command.workRamKB = 0;
            document.objects.Single(o => o.id == "control").diskKB++;
            Assert.Throws<CommandException>(() => CodeCaseCompiler.Install(new KernelRuntime(), new[] { document }));
        }

        [Test]
        public void EditorOffersOneRecipeForTwoPartsAndKeepsToolUseDirectional()
        {
            var document = CaseWithConversation();
            CaseNode Part(string id, string label)
            {
                document.objects.Add(new CaseObject { id = id, label = label, schema = "Item" });
                return Reveal(document, "info" + id, "intro", id);
            }
            var both = new[] { Part("bit", "드라이버심(-)"), Part("grip", "드라이버손잡이") };
            var catalog = new KernelRuntime();
            var plan = new CodeCaseBranchPlan(document, catalog);
            CaseCommand[] actions = plan.UnlockedCommands(both).ToArray();
            CaseCommand recipe = actions.Single(c => c.code == "combine" && c.argumentIds.Length == 1);
            Assert.That(plan.CommandCaption(recipe, recipe.argumentIds), Is.EqualTo("조합(드라이버심(-), 드라이버손잡이)"));
            Assert.That(plan.CommandCaption(recipe, recipe.argumentIds, useIds: true), Is.EqualTo("조합(bit, grip)"));
            Assert.That(actions.Count(c => c.code == "open"), Is.EqualTo(2));
            Assert.That(plan.UnlockedCommands(both[0]).Any(c => c.code == "open" && c.targetId == c.argumentIds[0]), Is.False);
            CaseNode existing = Add(document, CaseNodeKind.Command, "assembled");
            existing.command = new CaseCommand { templateKey = recipe.templateKey, targetId = "grip", argumentIds = new[] { "bit" } };
            foreach (var part in both) Wire(document, part.id, existing.id);
            plan = new CodeCaseBranchPlan(document, catalog);
            Assert.That(plan.UnlockedCommands(both).Any(c => c.code == "combine" && c.argumentIds.Length == 1), Is.False);
            Assert.That(plan.UncreatedBranchCount(both[0]).Value, Is.EqualTo(new System.Numerics.BigInteger(plan.UnlockedCommands(both[0]).LongCount())));
        }

        [Test]
        public void UncreatedBranchCountsMatchEveryAvailableCommandAndShrinkAfterCreation()
        {
            CodeCaseDocument document = CaseWithConversation();
            CaseNode source = document.nodes.Single(node => node.id == "sourceWitness");
            for (int i = 0; i < 6; i++)
            {
                string id = "extraTopic" + i;
                document.objects.Add(new CaseObject { id = id, schema = "Keyword" });
                Reveal(document, "reveal" + i, "intro", id);
            }
            document.objects.Add(new CaseObject { id = "extraPlace", schema = "Place" });
            Reveal(document, "revealPlace", "intro", "extraPlace");
            var catalog = new KernelRuntime();
            var plan = new CodeCaseBranchPlan(document, catalog);
            foreach (CaseNode info in document.nodes.Where(node => node.kind == CaseNodeKind.Information))
                Assert.That(plan.UncreatedBranchCount(info).Value, Is.EqualTo(new System.Numerics.BigInteger(plan.UnlockedCommands(info).LongCount())));
            CaseCommand[] candidates = plan.UnlockedCommands(source).ToArray();
            Assert.That(candidates.Length, Is.GreaterThan(4));
            Assert.That(plan.UncreatedBranchCount(document.EntryMail), Is.Null);

            CaseNode command = Add(document, CaseNodeKind.Command, "created");
            command.command = candidates.First(candidate => candidate.argumentIds.Length == 2);
            Wire(document, source.id, command.id);
            plan = new CodeCaseBranchPlan(document, catalog);
            Assert.That(plan.UncreatedBranchCount(source), Is.EqualTo(new System.Numerics.BigInteger(candidates.Length - 1)));
            document.nodes.Remove(command);
            document.links.RemoveAll(link => link.to == command.id);
            plan = new CodeCaseBranchPlan(document, catalog);
            Assert.That(plan.UncreatedBranchCount(source), Is.EqualTo(new System.Numerics.BigInteger(candidates.Length)));
        }

        [Test]
        public void LargeLegacyPathCountsDoNotRequireEnumeratingArgumentCombinations()
        {
            var document = new CodeCaseDocument { version = 1, id = "manyBranches" };
            Add(document, CaseNodeKind.Mail, "mail");
            var catalog = new KernelRuntime();
            var schema = new EntitySchema("ManyArguments", "자료 조합", DataKind.Entity, catalog.Schemas.Require("Entity"));
            var operation = new Operation
            {
                Code = "combine",
                Parameters = Enumerable.Range(0, 12).Select(index => DataTypes.Parameter("input" + index, "Keyword")).ToArray()
            };
            schema.Operations.Add(operation);
            catalog.Schemas.Register(schema);
            document.objects.Add(new CaseObject { id = "combiner", schema = schema.Id });
            Reveal(document, "rootInfo", "mail", "combiner");
            for (int i = 0; i < 10; i++)
            {
                string id = "topic" + i;
                document.objects.Add(new CaseObject { id = id, schema = "Keyword" });
                Reveal(document, "topicInfo" + i, "mail", id);
            }
            CaseNode grant = Grant(document, "combine", "rootInfo", "combiner", operation.Key);
            var plan = new CodeCaseBranchPlan(document, catalog);
            Assert.That(plan.UncreatedBranchCount(grant), Is.EqualTo(new System.Numerics.BigInteger(1000000000000L)));
            Bind(document, grant.id, "created", Enumerable.Repeat("topic0", 12).ToArray());
            plan = new CodeCaseBranchPlan(document, catalog);
            Assert.That(plan.UncreatedBranchCount(grant), Is.EqualTo(new System.Numerics.BigInteger(999999999999L)));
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
        public void InformationFieldSelectionsArePartOfTheCaseFile()
        {
            const string json = "{\"version\":2,\"id\":\"fields\",\"nodes\":[{\"id\":\"reveal\",\"kind\":7," +
                "\"informationId\":\"witness\",\"informationFields\":[\"age\",\"gender\"]}]}";
            CodeCaseDocument document = CodeCaseAsset.Read(json);
            Assert.That(document.nodes.Single().informationFields, Is.EqualTo(new[] { "age", "gender" }));
        }

        [Test]
        public void SelectedFieldsBecomeObservationsAtTheMailChoiceDialogueAndThreadReport()
        {
            CodeCaseDocument document = CaseWithConversation();
            CaseObject witness = document.objects.Single(item => item.id == "sourceWitness");
            document.objects.Add(new CaseObject { id = "otherTopic", schema = "Keyword" });
            witness.fields = new[]
            {
                new CaseField { code = "age", value = Datum.Number(48) },
                new CaseField { code = "gender", value = Datum.Text("여") },
                new CaseField { code = "occupation", value = Datum.Text("대표") },
                new CaseField { code = "description", value = Datum.Text("추가 진술") },
                new CaseField { code = "topics", value = Datum.List(Datum.Ref(DataKind.Keyword, "otherTopic", "새 소재")) }
            };
            Reveal(document, "mailAge", "mail", witness.id, "age");
            Reveal(document, "choiceJob", "connect", witness.id, "occupation");
            document.nodes.Single(node => node.id == "sourceWitness").informationFields = new[] { "age", "gender" };
            CaseNode account = Reveal(document, "accountInfo", "account", witness.id, "gender", "topics");
            CaseNode ask = Grant(document, "askDetails", "initialTopic", witness.id, "ask(Keyword:)");
            ask.command.argumentIds = new[] { "initialTopic" };
            Bind(document, ask.id, "details");
            CaseNode report = Reveal(document, "reportInfo", "details", witness.id, "age", "description");

            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.RevealedBefore(report, witness.id), Does.Contain("age").And.Contain("occupation").And.Contain("gender"));
            Assert.That(plan.RevealedBefore(report, witness.id), Does.Not.Contain("description"));
            Assert.That(plan.UnlockedCommands(account).Any(command => command.code == "ask" &&
                command.argumentIds.SequenceEqual(new[] { "otherTopic" })), Is.True);

            KernelRuntime runtime = Play(document);
            string mail = CodeCaseCompiler.MailId(document.id);
            runtime.ReadMail(mail);
            runtime.ReadMail(mail);
            Assert.That(runtime.LastKnownValue(witness.id, "age").number, Is.EqualTo(48));
            Assert.That(runtime.LastKnownValue(witness.id, "occupation").kind, Is.EqualTo(DataKind.Empty));
            Assert.That(runtime.LastKnownValue(witness.id, "gender").kind, Is.EqualTo(DataKind.Empty));
            runtime.Entity(witness.id).SetValue("age", Datum.Number(49));
            runtime.Entity(witness.id).SetValue("occupation", Datum.Text("편집자"));
            runtime.ChooseMail(mail, "connect");
            Assert.That(runtime.LastKnownValue(witness.id, "occupation").text, Is.EqualTo("편집자"));
            Assert.That(runtime.LastKnownValue(witness.id, "gender").kind, Is.EqualTo(DataKind.Empty));
            runtime.AdvanceTerminalConversation(30);
            runtime.ContinueTerminalLine();
            Assert.That(runtime.LastKnownValue(witness.id, "gender").text, Is.EqualTo("여"));
            Assert.That(runtime.IsDiscovered("otherTopic"), Is.False);
            runtime.AdvanceTerminalConversation(30);
            Assert.That(runtime.IsDiscovered("otherTopic"), Is.True);
            Assert.That(runtime.LastKnownValue(witness.id, "description").kind, Is.EqualTo(DataKind.Empty));
            Assert.That(runtime.Execute("sourceWitness.ask(initialTopic)").Value.kind, Is.EqualTo(DataKind.Task));
            Assert.That(runtime.LastKnownValue(witness.id, "description").kind, Is.EqualTo(DataKind.Empty));
            runtime.Tick(1);
            Assert.That(runtime.LastKnownValue(witness.id, "description").text, Is.EqualTo("추가 진술"));
            Assert.That(runtime.LastKnownValue(witness.id, "age").number, Is.EqualTo(48));
            Assert.That(runtime.Observations.Count(item => item.subjectId == witness.id && item.field == "age"), Is.EqualTo(1));
            Assert.That(runtime.Observations.Count(item => item.subjectId == witness.id && item.field == "gender"), Is.EqualTo(1));

            KernelRuntime restored = Play(document);
            restored.Restore(runtime.Capture());
            Assert.That(restored.LastKnownValue(witness.id, "description").text, Is.EqualTo("추가 진술"));
        }

        [Test]
        public void ASharedInformationNodeLocksOnlyFieldsKnownBeforeEveryIncomingDelivery()
        {
            CodeCaseDocument document = CaseWithConversation();
            CaseObject witness = document.objects.Single(item => item.id == "sourceWitness");
            witness.fields = new[] { new CaseField { code = "age", value = Datum.Number(48) } };
            Reveal(document, "earlier", "connect", witness.id, "age");
            CaseNode shared = Reveal(document, "shared", "intro", witness.id, "age");
            Wire(document, "decline", shared.id);
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.RevealedBefore(shared, witness.id), Does.Not.Contain("age"));
            Assert.That(plan.RevealedBefore(document.nodes.Single(node => node.id == "intro"), witness.id), Does.Contain("age"));

            KernelRuntime connected = Play(document);
            string mail = CodeCaseCompiler.MailId(document.id);
            connected.ReadMail(mail);
            connected.ChooseMail(mail, "connect");
            connected.AdvanceTerminalConversation(30);
            connected.ContinueTerminalLine();
            Assert.That(connected.Observations.Count(item => item.subjectId == witness.id && item.field == "age"), Is.EqualTo(1));

            KernelRuntime declined = Play(document);
            declined.ReadMail(mail);
            declined.ChooseMail(mail, "decline");
            Assert.That(declined.LastKnownValue(witness.id, "age").number, Is.EqualTo(48));
            document.links.RemoveAll(link => link.from == "decline" && link.to == shared.id);
            plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.RevealedBefore(shared, witness.id), Does.Contain("age"));
            Assert.That(shared.informationFields, Is.EqualTo(new[] { "age" }));
        }

        [Test]
        public void FieldKnowledgeConvergesWithRequiredInputsAndUpdatesWhenWiresChange()
        {
            CodeCaseDocument document = CaseWithConversation();
            document.objects.Add(new CaseObject { id = "searchRoom", schema = "Place", knownAtStart = true });
            Grant(document, "search", "mail", "searchRoom", "look()");
            Bind(document, "search", "searchReport");
            Reveal(document, "ageInfo", "searchReport", "sourceWitness", "age");
            document.nodes.Single(node => node.id == "sourceWitness").informationFields = new[] { "occupation" };
            CaseNode ask = Grant(document, "askBoth", "initialTopic", "sourceWitness", "ask(Keyword:)");
            ask.command.argumentIds = new[] { "initialTopic" };
            Wire(document, "ageInfo", ask.id);
            Bind(document, ask.id, "answered");
            CaseNode later = Reveal(document, "later", "answered", "sourceWitness", "age");
            document.initialObservations = new[] { new ObservationDefinition { subjectId = "sourceWitness", field = "gender", value = Datum.Text("여") } };

            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.RevealedBefore(later, "sourceWitness"), Does.Contain("age").And.Contain("occupation").And.Contain("gender"));
            Assert.That(plan.RevealedBefore(later, "sourceWitness"), Does.Not.Contain("description"));
            document.links.RemoveAll(link => link.from == "ageInfo" && link.to == ask.id);
            plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.RevealedBefore(later, "sourceWitness"), Does.Not.Contain("age"));
            Assert.That(plan.RevealedBefore(later, "sourceWitness"), Does.Contain("occupation").And.Contain("gender"));
            Assert.That(plan.RevealedBefore(document.nodes.Single(node => node.id == "sourceWitness"), "sourceWitness"), Does.Not.Contain("occupation"));
            Assert.That(later.informationFields, Is.EqualTo(new[] { "age" }));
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
