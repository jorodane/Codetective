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
            var document = new CodeCaseDocument { id = "testCase" };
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
                Assert.That(runtime.Execute("공식기록.확인()").Success, Is.True);
                Assert.That(runtime.Execute("행사사진.확인()").Success, Is.True);
                Assert.That(runtime.Execute("대조자료.대조()").Success, Is.True);
                Assert.That(runtime.GetTrigger("case01_editor_draft.discrepancy_confirmed"), Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(scenario); }
        }
#endif
    }
}
