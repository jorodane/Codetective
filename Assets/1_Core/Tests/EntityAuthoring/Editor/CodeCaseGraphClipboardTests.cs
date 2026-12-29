using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests
{
    public sealed class CodeCaseGraphClipboardTests
    {
        private static CodeCaseDocument Case(string id)
        {
            var document = new CodeCaseDocument { id = id, title = id, graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };
            Node(document, CaseNodeKind.Mail, "mail").mail.subject = id + " report";
            return document;
        }

        private static CaseNode Node(CodeCaseDocument document, CaseNodeKind kind, string id, float x = 0, float y = 0)
        {
            var node = new CaseNode { id = id, title = id, kind = kind, x = x, y = y };
            document.nodes.Add(node);
            return node;
        }

        private static void Wire(CodeCaseDocument document, CaseNode from, CaseNode to) =>
            document.links.Add(new CaseLink { from = from.id, to = to.id });

        private static CaseObject Person(CodeCaseDocument document, string id)
        {
            var item = new CaseObject { id = id, schema = "Person", label = id };
            document.objects.Add(item);
            return item;
        }

        private static TextTranslation Translation(string key, string text, string language = "ko") =>
            new TextTranslation { key = key, text = text, language = language };

        private static CaseNode Pasted(CaseGraphPaste paste, string title) => paste.Nodes.Single(node => node.title == title);
        private static CaseObject PastedObject(CaseGraphPaste paste, string label) => paste.Objects.Single(item => item.label == label);
        private static void HasWire(CaseGraphPaste paste, string from, string to) =>
            Assert.That(paste.Links.Any(link => link.from == from && link.to == to), Is.True, from + " -> " + to);

        [Test]
        public void CopyingATapeRemapsItsPrivateSpeakerAndTranscriptTranslation()
        {
            var source = Case("original");
            var speaker = Person(source, "witness");
            var tape = new CaseObject { id = "tape", label = "사본", schema = "Recording", recording = new[]
            {
                new RecordingSegment { seconds = 2.4, speakerId = speaker.id, text = "통화 중", textKey = "voice.line", peaks = "03121" }
            }};
            source.objects.Add(tape);
            source.translations = new[] { Translation("voice.line", "통화 중") };
            CaseNode info = Node(source, CaseNodeKind.Information, "delivery");
            info.informationId = tape.id;
            Wire(source, source.EntryMail, info);
            var paste = CodeCaseGraphClipboard.PreparePaste(Case("destination"), CodeCaseGraphClipboard.Copy(source, new[] { info.id }), 0, 0);
            RecordingSegment segment = PastedObject(paste, "사본").recording.Single();
            Assert.That(segment.speakerId, Is.EqualTo(PastedObject(paste, "witness").id).And.Not.EqualTo(speaker.id));
            Assert.That(segment.textKey, Is.EqualTo(paste.Translations.Single().key));
            Assert.That(segment.peaks, Is.EqualTo("03121"));
            Assert.That(segment.seconds, Is.EqualTo(2.4).Within(0.001));
        }

        [Test]
        public void RemovingTheResponseThatOpensAnInspectionFaceIsReportedDuringValidation()
        {
            var document = Case("original");
            document.objects.Add(new CaseObject { id = "box", schema = "Item", label = "상자",
                inspection = new EvidenceLayout { faces = new[] { new InspectionFace {
                    after = CodeCaseCompiler.ReportFlag(document.id, "missingCover") } } } });
            Assert.That(() => new CodeCaseCompiler(document),
                Throws.TypeOf<CommandException>().With.Message.Contains("missingCover"));
        }

        [Test]
        public void CopyingAnInspectionRemapsItsReferenceAndKeepsTheResponseOnTheSameFace()
        {
            var source = Case("original");
            var witness = Person(source, "witness");
            var folder = new CaseObject { id = "folder", schema = "Document", label = "서류",
                inspection = new EvidenceLayout { faces = new[] { new InspectionFace { side = EvidenceSide.Back,
                    parts = new[] { new InspectionPart { id = "fold", w = 60, h = 50,
                        referenceId = witness.id, labelKey = "fold.label", noteKey = "fold.note" } },
                    marks = new[] { new FrameMark { kind = FrameStroke.Text, w = 55, h = 30, textKey = "signature" } }
                } } } };
            source.objects.Add(folder);
            source.translations = new[] { Translation("fold.label", "접힌 곳"), Translation("fold.note", "수취인 서명"),
                Translation("signature", "J. Kim") };
            var info = Node(source, CaseNodeKind.Information, "arrival");
            info.informationId = folder.id;
            var command = Node(source, CaseNodeKind.Command, "inspect");
            command.command.targetId = folder.id;
            command.command.templateKey = "examine()";
            var response = Node(source, CaseNodeKind.Response, "check");
            response.response.partId = "fold";
            Wire(source, source.EntryMail, info);
            Wire(source, info, command);
            Wire(source, command, response);
            var initial = folder.inspection.faces.Single();
            folder.inspection.faces = new[] { initial, new InspectionFace { side = EvidenceSide.Back, blank = true,
                after = CodeCaseCompiler.ReportFlag(source.id, response.id) } };
            var paste = CodeCaseGraphClipboard.PreparePaste(Case("destination"),
                CodeCaseGraphClipboard.Copy(source, new[] { info.id, command.id, response.id }), 0, 0);
            var copied = PastedObject(paste, "서류");
            var face = copied.inspection.Face(EvidenceSide.Back);
            Assert.That(copied.inspection.faces.Last().after, Is.EqualTo(
                CodeCaseCompiler.ReportFlag("destination", Pasted(paste, "check").id)));
            var part = face.parts.Single();
            Assert.That(face.side, Is.EqualTo(EvidenceSide.Back));
            Assert.That(part.referenceId, Is.EqualTo(PastedObject(paste, "witness").id).And.Not.EqualTo(witness.id));
            Assert.That(Pasted(paste, "inspect").command.targetId, Is.EqualTo(copied.id));
            Assert.That(Pasted(paste, "check").response.partId, Is.EqualTo(part.id));
            Assert.That(paste.Translations.Select(t => t.key),
                Is.EquivalentTo(new[] { part.labelKey, part.noteKey, face.marks.Single().textKey }));
        }

        [Test]
        public void CopyingARoomKeepsItsMovingSoundSourceAndRemapsTheTranscript()
        {
            var original = Case("original");
            var speaker = Person(original, "witness");
            speaker.placement = new FieldPlacement { placeId = "dock" };
            var room = new CaseObject { id = "dock", label = "부두", schema = "Place",
                map = new FieldLayout { enabled = true, entryMeters = 60, sounds = new[]
                {
                    new FieldSoundCue { sourceId = speaker.id,
                        segment = new RecordingSegment { speakerId = speaker.id, textKey = "dock.voice", text = "왔어요." } }
                } } };
            original.objects.Add(room);
            original.translations = new[] { Translation("dock.voice", "왔어요.") };
            var info = Node(original, CaseNodeKind.Information, "arrival");
            info.informationId = room.id;
            Wire(original, original.EntryMail, info);
            var paste = CodeCaseGraphClipboard.PreparePaste(Case("destination"), CodeCaseGraphClipboard.Copy(original, new[] { info.id }), 0, 0);
            var dock = PastedObject(paste, "부두");
            var witness = PastedObject(paste, "witness");
            var cue = dock.map.sounds.Single();
            Assert.That(cue.sourceId, Is.EqualTo(witness.id).And.Not.EqualTo(speaker.id));
            Assert.That(cue.segment.speakerId, Is.EqualTo(witness.id));
            Assert.That(cue.segment.textKey, Is.EqualTo(paste.Translations.Single().key));
            Assert.That(witness.placement.placeId, Is.EqualTo(dock.id));
        }

        [Test]
        public void CopyContainsOnlySelectionInternalWiresAndReferencedData()
        {
            CodeCaseDocument source = Case("source");
            CaseNode choice = Node(source, CaseNodeKind.MailChoice, "choice");
            CaseNode start = Node(source, CaseNodeKind.Conversation, "start");
            CaseNode line = Node(source, CaseNodeKind.Dialogue, "line", 500, 200);
            CaseNode info = Node(source, CaseNodeKind.Information, "info", 900, 240);
            Wire(source, source.EntryMail, choice);
            Wire(source, choice, start);
            Wire(source, start, line);
            Wire(source, line, info);
            CaseObject reporter = Person(source, "reporter");
            reporter.fields = new[] { new CaseField { code = "description", value = Datum.Text("[[victim|피해자]]") } };
            Person(source, "victim");
            Person(source, "unrelated");
            info.informationId = "reporter";
            line.dialogue.text = "신고자 [[reporter|Maggie]] / [[headquarters|본부]]";
            line.dialogue.textKey = "source.line";
            source.translations = new[] { Translation("source.line", "[[reporter|신고자]]"), Translation("unrelated", "다른 번역") };
            string before = JsonUtility.ToJson(source);

            string clipboard = CodeCaseGraphClipboard.Copy(source, new[] { line.id, info.id, line.id, "missing" });
            Assert.That(CodeCaseGraphClipboard.IsGraphText(clipboard), Is.True);
            CaseGraphClipboardData fragment = CodeCaseGraphClipboard.Read(clipboard);
            Assert.That(fragment.nodes.Select(node => node.id), Is.EqualTo(new[] { "line", "info" }));
            Assert.That(fragment.links.Select(link => (link.from, link.to)), Is.EqualTo(new[] { ("line", "info") }));
            Assert.That(fragment.objects.Select(item => item.id), Is.EquivalentTo(new[] { "reporter", "victim" }));
            Assert.That(fragment.translations.Select(row => row.key), Is.EqualTo(new[] { "source.line" }));
            Assert.That(fragment.externalObjectIds, Is.EqualTo(new[] { "headquarters" }));
            Assert.That(JsonUtility.ToJson(source), Is.EqualTo(before));
        }

        [Test]
        public void SameCasePasteKeepsDataIdsButCopiesNodeIdsLayoutAndInternalEdges()
        {
            CodeCaseDocument document = Case("caseOne");
            CaseNode line = Node(document, CaseNodeKind.Dialogue, "line", 100, 200);
            line.editorWidth = 480; line.editorHeight = 280;
            line.dialogue.text = "증인 [[reporter|Maggie]]";
            CaseNode reveal = Node(document, CaseNodeKind.Information, "reveal", 700, 335);
            reveal.informationId = "reporter";
            Person(document, "reporter");
            Wire(document, line, reveal);
            string clipboard = CodeCaseGraphClipboard.Copy(document, new[] { line.id, reveal.id });
            string before = JsonUtility.ToJson(document);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(document, clipboard, 2000, 1200);
            Assert.That(JsonUtility.ToJson(document), Is.EqualTo(before), "planning must not edit the case");
            CaseNode copiedLine = Pasted(paste, "line"), copiedReveal = Pasted(paste, "reveal");
            Assert.That(copiedLine.id, Is.Not.EqualTo(line.id));
            Assert.That(copiedReveal.id, Is.Not.EqualTo(reveal.id));
            Assert.That(copiedLine.x, Is.EqualTo(2000));
            Assert.That(copiedLine.y, Is.EqualTo(1200));
            Assert.That(copiedReveal.x - copiedLine.x, Is.EqualTo(reveal.x - line.x));
            Assert.That(copiedReveal.y - copiedLine.y, Is.EqualTo(reveal.y - line.y));
            Assert.That(CodeCaseGraphLayout.Size(copiedLine), Is.EqualTo(CodeCaseGraphLayout.Size(line)));
            Assert.That(copiedLine.dialogue.text, Is.EqualTo(line.dialogue.text));
            Assert.That(copiedReveal.informationId, Is.EqualTo("reporter"));
            Assert.That(paste.Objects, Is.Empty);
            Assert.That(paste.MissingObjectIds, Is.Empty);
            HasWire(paste, copiedLine.id, copiedReveal.id);

            paste.Apply(document);
            CaseGraphPaste second = CodeCaseGraphClipboard.PreparePaste(document, clipboard, 2000, 1200);
            Assert.That(Pasted(second, "line").y, Is.GreaterThan(copiedLine.y + copiedLine.editorHeight));
            Assert.That(Pasted(second, "reveal").y - Pasted(second, "line").y, Is.EqualTo(135));
            second.Apply(document);
            Assert.That(document.nodes.Select(node => node.id).Distinct().Count(), Is.EqualTo(document.nodes.Count));
            Assert.That(document.objects.Count, Is.EqualTo(1));
            Assert.That(document.links.Count, Is.EqualTo(3));
        }

        [Test]
        public void ForeignCasePasteRemapsLocalObjectsAndTranslationKeysAndCompilesWithOriginal()
        {
            CodeCaseDocument source = Case("firstCase"), destination = Case("secondCase");
            CaseObject reporter = Person(source, "reporter"), victim = Person(source, "victim");
            Person(source, "translationOnly");
            Person(source, "unused");
            reporter.labelKey = "first.reporter";
            reporter.fields = new[]
            {
                new CaseField { code = "description", value = Datum.Text("계약 상대 [[victim|Victor]]", "first.description") }
            };
            source.translations = new[]
            {
                Translation("first.reporter", "Maggie"),
                Translation("first.description", "[[victim|Victor]] / [[translationOnly|관계자]]"),
                Translation("first.text", "한국어 [[victim|Victor]]"),
                Translation("first.text", "English [[victim|Victim]]", "en"),
                Translation("first.choice", "연결"),
                Translation("unused.key", "unused")
            };
            CaseNode choice = Node(source, CaseNodeKind.MailChoice, "choice", 400);
            choice.titleKey = "first.choice";
            CaseNode begin = Node(source, CaseNodeKind.Conversation, "conversation", 700);
            begin.contactId = reporter.id;
            CaseNode line = Node(source, CaseNodeKind.Dialogue, "statement", 1100);
            line.dialogue.text = "[[reporter|신고자]]는 [[victim|피해자]]를 찾고 있습니다.";
            line.dialogue.textKey = "first.text";
            CaseNode reveal = Node(source, CaseNodeKind.Information, "reveal", 1500);
            reveal.informationId = reporter.id;
            Wire(source, source.EntryMail, choice); Wire(source, choice, begin); Wire(source, begin, line); Wire(source, line, reveal);
            source.EntryMail.mail.body = "first mail";
            destination.EntryMail.mail.body = "keep this mail";
            destination.translations = new[] { Translation("second.own", "기존 번역") };
            string clipboard = CodeCaseGraphClipboard.Copy(source, source.nodes.Select(node => node.id));
            string original = JsonUtility.ToJson(source);

            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, clipboard, 20, 500);
            Assert.That(paste.ReusedEntryMail, Is.True);
            Assert.That(paste.Nodes.Length, Is.EqualTo(4));
            Assert.That(paste.Objects.Select(item => item.label), Is.EquivalentTo(new[] { "reporter", "victim", "translationOnly" }));
            CaseObject copiedReporter = PastedObject(paste, "reporter"), copiedVictim = PastedObject(paste, "victim");
            CaseObject translatedOnly = PastedObject(paste, "translationOnly");
            CaseNode copiedLine = Pasted(paste, "statement"), copiedBegin = Pasted(paste, "conversation");
            Assert.That(copiedReporter.id, Is.Not.EqualTo(reporter.id));
            Assert.That(copiedVictim.id, Is.Not.EqualTo(victim.id));
            Assert.That(copiedBegin.contactId, Is.EqualTo(copiedReporter.id));
            Assert.That(Pasted(paste, "reveal").informationId, Is.EqualTo(copiedReporter.id));
            ObjectReferenceText text = ObjectReferenceText.Parse(copiedLine.dialogue.text);
            Assert.That(text.Text, Is.EqualTo(ObjectReferenceText.PlainText(line.dialogue.text)));
            Assert.That(text.Spans.Select(span => span.Id), Is.EqualTo(new[] { copiedReporter.id, copiedVictim.id }));
            Assert.That(copiedLine.dialogue.textKey, Is.Not.EqualTo(line.dialogue.textKey));
            Assert.That(paste.Translations.Where(row => row.key == copiedLine.dialogue.textKey).Select(row => row.language),
                Is.EquivalentTo(new[] { "ko", "en" }));
            Assert.That(ObjectReferenceText.Parse(paste.Translations.Single(row => row.key == copiedLine.dialogue.textKey && row.language == "en").text)
                .Spans.Single().Id, Is.EqualTo(copiedVictim.id));
            Datum description = copiedReporter.fields.Single().value;
            Assert.That(ObjectReferenceText.Parse(description.text).Spans.Single().Id, Is.EqualTo(copiedVictim.id));
            Assert.That(ObjectReferenceText.Parse(paste.Translations.Single(row => row.key == description.textKey).text).Spans.Select(span => span.Id),
                Is.EqualTo(new[] { copiedVictim.id, translatedOnly.id }));
            Assert.That(paste.MissingObjectIds, Is.Empty);
            HasWire(paste, destination.EntryMail.id, Pasted(paste, "choice").id);
            paste.Apply(destination);
            Assert.That(destination.nodes.Count(node => node.kind == CaseNodeKind.Mail), Is.EqualTo(1));
            Assert.That(destination.EntryMail.mail.body, Is.EqualTo("keep this mail"));
            Assert.That(destination.translations.Any(row => row.key == "second.own" && row.text == "기존 번역"), Is.True);
            Assert.That(JsonUtility.ToJson(source), Is.EqualTo(original));

            var runtime = new KernelRuntime();
            Assert.DoesNotThrow(() => CodeCaseCompiler.Install(runtime, new[] { source, destination }));
            StoryMail mail = runtime.Inbox(Mailbox.Kernel).Single(item => item.id == CodeCaseCompiler.MailId(destination.id));
            runtime.ReadMail(mail.id);
            runtime.ChooseMail(mail.id, Pasted(paste, "choice").id);
            runtime.AdvanceTerminalConversation(60);
            Assert.That(runtime.Entity(copiedReporter.id), Is.Not.Null);
            Assert.That(runtime.IsDiscovered(copiedReporter.id), Is.True);
        }

        [Test]
        public void ForeignPasteRewritesTypedReferencesIncludingCollectionsButNotPlainNames()
        {
            CodeCaseDocument source = Case("typedSource"), destination = Case("typedDestination");
            CaseObject a = Person(source, "personA"), b = Person(source, "personB"), c = Person(source, "personC");
            a.fields = new[]
            {
                new CaseField { code = "relations", value = Datum.Dict(Datum.Ref(DataKind.Person, b.id, b.label),
                    Datum.List(Datum.Ref(DataKind.Person, c.id, c.label), Datum.Text("[[personB|B]]"))) }
            };
            b.fields = new[] { new CaseField { code = "cyclicReference", value = Datum.Ref(DataKind.Person, a.id, a.label) } };
            CaseNode node = Node(source, CaseNodeKind.Response, "response");
            node.response.result = Datum.Text("personA는 문자 그대로, [[personA|A]]는 참조");
            node.response.argumentIds = new[] { a.id, "shared" };
            node.response.discoveries = new[] { b.id };
            node.response.reports = new[] { new ObservationDefinition { subjectId = a.id, keywordId = b.id, sourceId = c.id,
                statement = "[[personC|C]]", value = Datum.List(Datum.Ref(DataKind.Person, a.id, "A")) } };
            node.response.writes = new[] { new OperationFieldWrite { TargetEntityId = c.id, Field = "field", Value = Datum.Ref(DataKind.Person, a.id, "A") } };
            node.response.onReport.withdrawEvidence = new[] { b.id };
            node.response.onReport.releaseReferences = new[] { a.id }; // a player alias, not an object ID
            node.response.onReport.triggers = new[] { new TriggerValue { id = a.id, value = true } };

            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination,
                CodeCaseGraphClipboard.Copy(source, new[] { node.id }), 0, 800, new[] { "shared" });
            CaseObject pa = PastedObject(paste, a.label), pb = PastedObject(paste, b.label), pc = PastedObject(paste, c.label);
            CaseResponse response = paste.Nodes.Single().response;
            Assert.That(response.result.text, Is.EqualTo("personA는 문자 그대로, [[" + pa.id + "|A]]는 참조"));
            Assert.That(response.argumentIds, Is.EqualTo(new[] { pa.id, "shared" }));
            Assert.That(response.discoveries, Is.EqualTo(new[] { pb.id }));
            ObservationDefinition report = response.reports.Single();
            Assert.That((report.subjectId, report.keywordId, report.sourceId), Is.EqualTo((pa.id, pb.id, pc.id)));
            Assert.That(ObjectReferenceText.Parse(report.statement).Spans.Single().Id, Is.EqualTo(pc.id));
            Assert.That(report.value.Elements.Single().id, Is.EqualTo(pa.id));
            Assert.That(response.writes.Single().TargetEntityId, Is.EqualTo(pc.id));
            Assert.That(response.writes.Single().Value.id, Is.EqualTo(pa.id));
            Assert.That(response.onReport.withdrawEvidence, Is.EqualTo(new[] { pb.id }));
            Assert.That(response.onReport.releaseReferences, Is.EqualTo(new[] { a.id }));
            Assert.That(response.onReport.triggers.Single().id, Is.EqualTo(a.id));
            Datum[] entries = pa.fields.Single().value.Elements;
            Assert.That(entries[0].id, Is.EqualTo(pb.id));
            Assert.That(entries[1].Elements[0].id, Is.EqualTo(pc.id));
            Assert.That(ObjectReferenceText.Parse(entries[1].Elements[1].text).Spans.Single().Id, Is.EqualTo(pb.id));
            Assert.That(pb.fields.Single().value.id, Is.EqualTo(pa.id));
            Assert.That(paste.MissingObjectIds, Is.Empty);
        }

        [Test]
        public void SameCaseRestoresMissingReferencedDataWithoutOverwritingCurrentObjectsOrTranslations()
        {
            CodeCaseDocument source = Case("sameCase");
            CaseObject present = Person(source, "present"), removed = Person(source, "removed");
            CaseNode line = Node(source, CaseNodeKind.Dialogue, "line");
            line.dialogue.text = "[[present|현존]] [[removed|삭제]]";
            line.dialogue.textKey = "line.translation";
            source.translations = new[] { Translation("line.translation", "old"), Translation("line.translation", "EN", "en") };
            string json = CodeCaseGraphClipboard.Copy(source, new[] { line.id });
            present.label = "current";
            source.objects.Remove(removed);
            source.translations = new[] { Translation("line.translation", "current") };

            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(source, json, 1000, 200);
            Assert.That(paste.Objects.Select(item => item.id), Is.EqualTo(new[] { "removed" }));
            Assert.That(paste.Translations.Select(row => row.language), Is.EqualTo(new[] { "en" }));
            paste.Apply(source);
            Assert.That(source.objects.Single(item => item.id == "present").label, Is.EqualTo("current"));
            Assert.That(source.translations.Single(row => row.language == "ko").text, Is.EqualTo("current"));
            Assert.That(paste.Nodes.Single().dialogue.text, Is.EqualTo(line.dialogue.text));
        }

        [Test]
        public void ExistingRootIsNeverDuplicatedOrOverwrittenEvenForRootOnlyPaste()
        {
            CodeCaseDocument source = Case("one"), destination = Case("two");
            source.EntryMail.mail.body = "[[rootData|그 자료]]";
            Person(source, "rootData");
            string json = CodeCaseGraphClipboard.Copy(source, new[] { source.EntryMail.id });
            string before = JsonUtility.ToJson(destination);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, json, 500, 500);
            Assert.That(paste.ReusedEntryMail, Is.True);
            Assert.That(paste.Nodes, Is.Empty);
            Assert.That(paste.Objects, Is.Empty);
            paste.Apply(destination);
            Assert.That(JsonUtility.ToJson(destination), Is.EqualTo(before));

            var empty = new CodeCaseDocument { id = "empty" };
            CaseGraphPaste newRoot = CodeCaseGraphClipboard.PreparePaste(empty, json, 500, 500);
            Assert.That(newRoot.ReusedEntryMail, Is.False);
            newRoot.Apply(empty);
            Assert.That(empty.EntryMail.mail.body, Is.EqualTo("[[" + empty.objects.Single().id + "|그 자료]]"));
            Assert.That(empty.EntryMail.id, Is.Not.EqualTo(source.EntryMail.id));
        }

        [Test]
        public void ExistingBoundCommandIsReusedWithoutAddingPrerequisitesToIt()
        {
            CodeCaseDocument document = Case("bound");
            Person(document, "person");
            CaseNode info = Node(document, CaseNodeKind.Information, "info", 400);
            info.informationId = "person";
            CaseNode command = Node(document, CaseNodeKind.Command, "command", 700);
            command.command.targetId = "person";
            command.command.templateKey = "ask()";
            CaseNode response = Node(document, CaseNodeKind.Response, "response", 1000);
            response.response.result = Datum.Text("reply");
            Wire(document, document.EntryMail, info);
            Wire(document, info, command);
            Wire(document, command, response);

            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(document,
                CodeCaseGraphClipboard.Copy(document, document.nodes.Select(node => node.id)), 100, 700);
            Assert.That(paste.Nodes.Select(node => node.kind), Is.EquivalentTo(new[] { CaseNodeKind.Information, CaseNodeKind.Response }));
            Assert.That(paste.ReusedEntryMail, Is.True);
            Assert.That(paste.ReusedCommands, Is.EqualTo(1));
            Assert.That(paste.SkippedPrerequisiteLinks, Is.EqualTo(1));
            HasWire(paste, command.id, Pasted(paste, "response").id);
            HasWire(paste, document.EntryMail.id, Pasted(paste, "info").id);
            paste.Apply(document);
            Assert.That(document.nodes.Count(node => node.kind == CaseNodeKind.Command), Is.EqualTo(1));
            Assert.That(document.links.Where(link => link.to == command.id).Select(link => link.from), Is.EqualTo(new[] { info.id }));
            Assert.DoesNotThrow(() => new CodeCaseCompiler(document));
        }

        [Test]
        public void InternalGeneratedFlagsAndMailChoiceIdsAreRemappedButExternalFlagsAreNot()
        {
            CodeCaseDocument source = Case("flagSource"), destination = Case("flagDestination");
            CaseNode response = Node(source, CaseNodeKind.Response, "response");
            CaseNode condition = Node(source, CaseNodeKind.Condition, "condition");
            condition.condition.kind = CaseCheckKind.Flag;
            condition.condition.subject = CodeCaseCompiler.ReportFlag(source.id, response.id);
            response.response.onReport.triggers = new[] { new TriggerValue { id = condition.condition.subject, value = true },
                new TriggerValue { id = "external.story.flag", value = true } };
            CaseNode choice = Node(source, CaseNodeKind.MailChoice, "choice");
            CaseNode chosen = Node(source, CaseNodeKind.Condition, "chosen");
            chosen.condition.kind = CaseCheckKind.MailChoice; chosen.condition.subject = CodeCaseCompiler.MailId(source.id);
            chosen.condition.field = choice.id;

            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination,
                CodeCaseGraphClipboard.Copy(source, source.nodes.Select(node => node.id)), 1000, 1000);
            string report = CodeCaseCompiler.ReportFlag(destination.id, Pasted(paste, "response").id);
            Assert.That(Pasted(paste, "condition").condition.subject, Is.EqualTo(report));
            Assert.That(Pasted(paste, "response").response.onReport.triggers.Select(trigger => trigger.id),
                Is.EqualTo(new[] { report, "external.story.flag" }));
            Assert.That(Pasted(paste, "chosen").condition.subject, Is.EqualTo(CodeCaseCompiler.MailId(destination.id)));
            Assert.That(Pasted(paste, "chosen").condition.field, Is.EqualTo(Pasted(paste, "choice").id));
        }

        [Test]
        public void SharedReferencesAreNotCopiedAndMissingOnesAreReported()
        {
            CodeCaseDocument source = Case("sharedSource"), destination = Case("sharedDestination");
            CaseNode line = Node(source, CaseNodeKind.Dialogue, "line");
            line.dialogue.text = "[[shared|공용]] [[missing|누락]]";
            string clipboard = CodeCaseGraphClipboard.Copy(source, new[] { line.id });
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination, clipboard, 0, 800, new[] { "shared" });
            Assert.That(paste.Objects, Is.Empty);
            Assert.That(paste.Nodes.Single().dialogue.text, Is.EqualTo(line.dialogue.text));
            Assert.That(paste.MissingObjectIds, Is.EqualTo(new[] { "missing" }));
        }

        [TestCase("not JSON")]
        [TestCase("{\"format\":\"codetective.case-graph\",\"version\":50,\"caseVersion\":2}")]
        [TestCase("{\"format\":\"codetective.case-graph\",")]
        public void InvalidClipboardDoesNotChangeDocument(string clipboard)
        {
            CodeCaseDocument document = Case("unchanged");
            string before = JsonUtility.ToJson(document);
            Assert.That(() => CodeCaseGraphClipboard.PreparePaste(document, clipboard, 0, 0), Throws.TypeOf<CommandException>());
            Assert.That(JsonUtility.ToJson(document), Is.EqualTo(before));
        }

        [Test]
        public void DanglingOrDuplicateLinksAndIncompatibleVersionsAreRejectedBeforeMutation()
        {
            CodeCaseDocument document = Case("unchanged");
            CaseNode choice = Node(document, CaseNodeKind.MailChoice, "choice");
            Wire(document, document.EntryMail, choice);
            string text = CodeCaseGraphClipboard.Copy(document, document.nodes.Select(node => node.id));
            string before = JsonUtility.ToJson(document);
            CaseGraphClipboardData fragment = CodeCaseGraphClipboard.Read(text);
            fragment.links[0].to = "missing";
            Assert.That(() => CodeCaseGraphClipboard.PreparePaste(document, JsonUtility.ToJson(fragment), 0, 0), Throws.TypeOf<CommandException>());
            fragment = CodeCaseGraphClipboard.Read(text);
            fragment.links = fragment.links.Concat(fragment.links).ToArray();
            Assert.That(() => CodeCaseGraphClipboard.PreparePaste(document, JsonUtility.ToJson(fragment), 0, 0), Throws.TypeOf<CommandException>());
            fragment = CodeCaseGraphClipboard.Read(text);
            fragment.caseVersion = 1;
            Assert.That(() => CodeCaseGraphClipboard.PreparePaste(document, JsonUtility.ToJson(fragment), 0, 0), Throws.TypeOf<CommandException>());
            Assert.That(JsonUtility.ToJson(document), Is.EqualTo(before));
        }
        [Test]
        public void APreparedPasteCannotBeAppliedAgainOrToAnotherDocument()
        {
            CodeCaseDocument document = Case("one"), another = Case("two");
            CaseNode line = Node(document, CaseNodeKind.Dialogue, "line");
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(document,
                CodeCaseGraphClipboard.Copy(document, new[] { line.id }), 1000, 1000);
            string before = JsonUtility.ToJson(another);
            Assert.That(() => paste.Apply(another), Throws.TypeOf<CommandException>());
            Assert.That(JsonUtility.ToJson(another), Is.EqualTo(before));
            paste.Apply(document);
            before = JsonUtility.ToJson(document);
            Assert.That(() => paste.Apply(document), Throws.TypeOf<CommandException>());
            Assert.That(JsonUtility.ToJson(document), Is.EqualTo(before));
        }
    }
}
