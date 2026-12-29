using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Codetective.Tests.Authoring
{
    public sealed class CodeCaseAuthoringTests
    {
        private static CodeCaseDocument Draft()
        {
            var doc = new CodeCaseDocument { id = "workshop" };
            doc.nodes.Add(new CaseNode { kind = CaseNodeKind.Mail, id = "entry" });
            return doc;
        }

        private static CaseNode Give(CodeCaseDocument doc, CaseObject item, string from = "entry")
        {
            doc.objects.Add(item);
            var node = new CaseNode { kind = CaseNodeKind.Information, id = "get_" + item.id, informationId = item.id };
            doc.nodes.Add(node);
            doc.links.Add(new CaseLink { from = from, to = node.id });
            return node;
        }

        [Test]
        public void PartActionsUseRealToolsReuseExaminationAndGateOnlyTheNewFace()
        {
            var doc = Draft();
            var screw = new InspectionPart { id = "screw", w = 30, h = 30 };
            var tape = new InspectionPart { id = "tape", w = 40, h = 40 };
            var face = new InspectionFace { parts = new[] { screw } };
            var box = new CaseObject { id = "clockbox", schema = "Item", inspection = new EvidenceLayout { faces = new[] { face } } };
            Give(doc, box);
            Give(doc, new CaseObject { id = "driver", schema = "Tool" });
            doc.objects.Add(new CaseObject { id = "unseen", schema = "Tool" });
            var catalog = new KernelRuntime();
            CaseNode Make(InspectionPart part, string code)
            {
                var plan = new CodeCaseBranchPlan(doc, catalog);
                var action = plan.PartActions(box, part).Single(a => plan.Template(a.command).Code == code);
                return plan.AddCommandBranch(action.command, action.sources, "", 200, 100, doc.nodes, action);
            }

            var inspect = Make(screw, "examine");
            inspect.response.result = Datum.Text("groove");
            var open = Make(screw, "disassemble");
            var grant = new CodeCaseBranchPlan(doc, catalog).Grant(open);
            Assert.That(grant.command.toolPartId, Is.EqualTo(screw.id));
            Assert.That(doc.links.Where(l => l.to == grant.id).Select(l => l.from), Is.EquivalentTo(new[] { "get_clockbox", "get_driver" }));
            box.inspection.faces = new[] { face, new InspectionFace { after = CodeCaseCompiler.ReportFlag(doc.id, open.id), parts = new[] { tape } } };
            var take = Make(tape, "examine");
            take.response.result = Datum.Text("imprint");
            Assert.That(doc.links.Any(l => l.from == open.id && l.to == take.id), Is.True);
            Assert.That(doc.links.Any(l => l.from == open.id && l.to == inspect.id), Is.False);
            Assert.That(Make(tape, "examine"), Is.SameAs(take));
            Assert.That(doc.nodes.Count(n => n.kind == CaseNodeKind.Command), Is.EqualTo(2));
            var game = ClinicScenario.Create();
            CodeCaseCompiler.Install(game, new[] { doc });
            game.ReadMail(CodeCaseCompiler.MailId(doc.id));
            Assert.That(game.Execute("clockbox.examine()").Success, Is.True);
            Assert.That(game.InspectPart(5, 5).Message, Is.EqualTo("groove"));
            Assert.That(game.Execute("clockbox.disassemble(driver)").Success, Is.True);
            game.Tick(2);
            Assert.That(game.InspectPart(5, 5).Message, Is.EqualTo("imprint"));
        }

        [Test]
        public void SoundNodePreservesAnAuthoredMarkerAndReopensOnlyItsPositiveCheck()
        {
            var doc = Draft();
            var cue = new FieldSoundCue();
            var room = new CaseObject { id = "hall", schema = "Place", map = new FieldLayout { sounds = new[] { cue } } };
            Give(doc, room);
            var plan = new CodeCaseBranchPlan(doc, new KernelRuntime());
            var pin = plan.AddSoundCondition(room, cue, "bell", 22, 44);
            Assert.That(cue.pinTrigger, Is.EqualTo("workshop.bell"));
            Assert.That(pin.condition.subject, Is.EqualTo(cue.pinTrigger));
            Assert.That(plan.AddSoundCondition(room, cue, "again", 0, 0), Is.SameAs(pin));
            var linked = new CodeCaseBranchPlan(doc, new KernelRuntime());
            Assert.That(linked.CanExcludeAction(pin), Is.True);
            Assert.That(linked.ObjectUsages(room.id).Any(u => u.nodeId == pin.id && u.kind == CaseUsageKind.Use), Is.True);
            pin.condition.negate = true;
            Assert.That(plan.SoundCondition(cue), Is.Null);
            cue.pinTrigger = "custom.hall";
            Assert.That(plan.AddSoundCondition(room, cue, "heard", 0, 0).condition.subject, Is.EqualTo("custom.hall"));
            cue.segment.kind = RecordingPart.Silence;
            Assert.Throws<CommandException>(() => plan.AddSoundCondition(room, cue, "silent", 0, 0));
        }

        [Test]
        public void UsageAndExclusionFollowTypedReferencesAndIndependentAnswerAlternatives()
        {
            var doc = Draft();
            var a = Give(doc, new CaseObject { id = "sheet", schema = "Document" });
            doc.EntryMail.mail.body = "sheet is plain text";
            foreach (string id in new[] { "one", "two" })
            {
                var command = new CaseNode { id = id, kind = CaseNodeKind.Command,
                    command = new CaseCommand { targetId = "sheet", templateKey = id == "one" ? "read()" : "look()" } };
                var response = new CaseNode { id = id + "Result", kind = CaseNodeKind.Response };
                doc.nodes.Add(command);
                doc.nodes.Add(response);
                doc.links.Add(new CaseLink { from = a.id, to = command.id });
                doc.links.Add(new CaseLink { from = command.id, to = response.id });
                Give(doc, new CaseObject { id = id + "File", schema = "Document" }, response.id);
            }
            var slot = new CaseReportSlot { id = "proof", label = "근거", alternatives = new[]
                { new CaseReportAnswer { entityId = "oneFile" }, new CaseReportAnswer { entityId = "twoFile" } } };
            var page = new CaseReportPage { id = "form", questions = new[]
                { new CaseReportQuestion { id = "question", prompt = "보고", slots = new[] { slot } } } };
            doc.nodes.Add(new CaseNode { kind = CaseNodeKind.Report, id = "report", reportOrder = 1, reportPage = page });
            var plan = new CodeCaseBranchPlan(doc, new KernelRuntime());
            string before = JsonUtility.ToJson(doc);
            var usages = plan.ObjectUsages("oneFile").ToArray();
            Assert.That(usages.Any(u => u.kind == CaseUsageKind.Acquisition && u.nodeId == "oneResult"), Is.True);
            Assert.That(usages.Any(u => u.kind == CaseUsageKind.Report && u.nodeId == "report" && u.detail.Contains("근거")), Is.True);
            Assert.That(plan.ObjectUsages("sheet").Count(u => u.kind == CaseUsageKind.Use), Is.EqualTo(2));
            Assert.That(plan.CheckWithoutActions(new[] { "one" }).pages.Single().after, Is.True);
            Assert.That(plan.CheckWithoutActions(new[] { "oneResult", "twoResult" }).pages.Single().after, Is.False);
            var blocked = plan.CheckWithoutActions(new[] { "one", "two" }).pages.Single();
            Assert.That(blocked.before, Is.True);
            Assert.That(blocked.after, Is.False);
            Assert.That(blocked.blockers.Single(), Does.Contain("근거"));
            Assert.That(JsonUtility.ToJson(doc), Is.EqualTo(before));
        }

        [Test]
        public void CampaignReportSlotsAndCollapsedEdgesCanBeLocatedWithoutEditingCases()
        {
            var scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            int tested = 0;
            foreach (var doc in scenario.ReadCaseDocuments())
            {
                string original = JsonUtility.ToJson(doc);
                var plan = new CodeCaseBranchPlan(doc, new KernelRuntime());
                var owners = CodeCaseConversationGraph.Owners(doc);
                var phases = new HashSet<string>(doc.nodes.Select(n => n.phase).Where(p => !string.IsNullOrEmpty(p)));
                var view = new CodeCasePhaseView(doc, phases, owners);
                Assert.That(view.cards.Sum(c => c.members.Length), Is.EqualTo(doc.nodes.Count(n =>
                    !owners.ContainsKey(n.id) && !string.IsNullOrEmpty(n.phase))), doc.id);
                foreach (var page in CodeCaseReportGraph.OrderedNodes(doc))
                    foreach (var slot in page.reportPage.questions.SelectMany(q => q.slots))
                    {
                        foreach (var answer in slot.alternatives)
                        {
                            var usages = plan.ObjectUsages(answer.entityId).ToArray();
                            Assert.That(usages.Any(u => u.kind == CaseUsageKind.Report && u.nodeId == page.id), Is.True, doc.id + "/" + slot.id);
                        }
                        tested++;
                    }
                Assert.That(JsonUtility.ToJson(doc), Is.EqualTo(original), doc.id);
            }
            Assert.That(tested, Is.EqualTo(94));
        }

        [Test]
        public void CollapsingPhasesBundlesOuterEdgesAndPreservesConversationWires()
        {
            var doc = Draft();
            doc.EntryMail.phase = "first";
            var call = new CaseNode { id = "call", kind = CaseNodeKind.Conversation, phase = "first" };
            var line = new CaseNode { id = "line", kind = CaseNodeKind.Dialogue, conversationId = call.id };
            var report = new CaseNode { id = "report", kind = CaseNodeKind.Report, phase = "second" };
            var command = new CaseNode { id = "compare", kind = CaseNodeKind.Command, phase = "second", keepInParentGraph = true };
            doc.nodes.AddRange(new[] { call, line, report, command });
            doc.links.Add(new CaseLink { from = call.id, to = line.id });
            doc.links.Add(new CaseLink { from = line.id, to = command.id });
            doc.links.Add(new CaseLink { from = doc.EntryMail.id, to = report.id });
            string before = JsonUtility.ToJson(doc);
            var owners = CodeCaseConversationGraph.Owners(doc);
            var overview = new CodeCasePhaseView(doc, new HashSet<string> { "first", "second" }, owners);
            Assert.That(overview.cards.Count, Is.EqualTo(2));
            Assert.That(overview.cards[0].members.Length, Is.EqualTo(2));
            Assert.That(overview.cards[1].reports, Is.EqualTo(1));
            Assert.That(overview.wires.Single().Value, Is.EqualTo(2));
            Assert.That(overview.cards[0].outgoing, Is.EqualTo(2));
            Assert.That(overview.cards[1].incoming, Is.EqualTo(2));
            var partial = new CodeCasePhaseView(doc, new HashSet<string> { "second" }, owners);
            Assert.That(partial.wires.Count, Is.EqualTo(2));
            Assert.That(partial.wires.Keys.Select(k => k.From), Is.EquivalentTo(new[] { doc.EntryMail, call }));
            Assert.That(JsonUtility.ToJson(doc), Is.EqualTo(before));
        }

        [Test]
        public void ClipboardKeepsComparisonOrderPolicyAndRejectsConflictingReverseAnchors()
        {
            var doc = Draft();
            var command = new CaseNode { id = "compare", kind = CaseNodeKind.Command, command = new CaseCommand
                { targetId = "paper", templateKey = "compare(Document:)", argumentIds = new[] { "letter" }, unordered = true } };
            doc.nodes.Add(command);
            string copy = CodeCaseGraphClipboard.Copy(doc, new[] { command.id });
            var paste = CodeCaseGraphClipboard.PreparePaste(Draft(), copy, 0, 0);
            Assert.That(paste.Nodes.Single().command.unordered, Is.True);
            command.command.unordered = false;
            command.command.targetId = "letter";
            command.command.argumentIds = new[] { "paper" };
            Assert.Throws<CommandException>(() => CodeCaseGraphClipboard.PreparePaste(doc, copy, 0, 0));
        }
    }
}
