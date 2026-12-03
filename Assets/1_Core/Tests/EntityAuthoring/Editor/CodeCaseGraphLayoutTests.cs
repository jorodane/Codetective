using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests
{
    public sealed class CodeCaseGraphLayoutTests
    {
        [Test]
        public void ExpandingAnExistingGraphPreservesItsSeparatedNodesAndAuthoredContent()
        {
            var document = new CodeCaseDocument { id = "caseCards" };
            document.nodes.AddRange(new[]
            {
                Node("mail", CaseNodeKind.Mail, 0, 152),
                Node("choice", CaseNodeKind.MailChoice, 246, 76),
                Node("decline", CaseNodeKind.MailChoice, 246, 251),
                Node("conversation", CaseNodeKind.Conversation, 492, 76),
                Node("intro", CaseNodeKind.Dialogue, 738, 76),
                Node("second", CaseNodeKind.Dialogue, 984, 76),
                Node("info", CaseNodeKind.Information, 984, 253),
                Node("command", CaseNodeKind.Command, 1230, 253),
                Node("response", CaseNodeKind.Response, 1476, 76),
                Node("other", CaseNodeKind.Information, 1476, 253)
            });
            document.EntryMail.mail.subject = "실종 신고";
            document.EntryMail.mail.body = "신고자 [[reporter|Maggie]]의 요청입니다.";
            document.nodes[4].dialogue.text = "첫 대사";
            document.nodes[4].dialogue.textKey = "case.intro";
            document.links.Add(new CaseLink { from = "mail", to = "choice" });
            document.links.Add(new CaseLink { from = "choice", to = "conversation" });
            document.links.Add(new CaseLink { from = "conversation", to = "intro" });
            document.links.Add(new CaseLink { from = "intro", to = "second" });
            string[] wires = document.links.Select(link => link.from + ":" + link.to).ToArray();

            Assert.That(CodeCaseGraphLayout.Upgrade(document), Is.True);
            Assert.That(document.graphLayoutVersion, Is.EqualTo(CodeCaseGraphLayout.CurrentVersion));
            for (int i = 0; i < document.nodes.Count; i++)
            for (int j = i + 1; j < document.nodes.Count; j++)
                Assert.That(Overlap(document.nodes[i], document.nodes[j]), Is.False,
                    document.nodes[i].id + " overlaps " + document.nodes[j].id);

            Assert.That(document.links.Select(link => link.from + ":" + link.to), Is.EqualTo(wires));
            Assert.That(document.EntryMail.mail.subject, Is.EqualTo("실종 신고"));
            Assert.That(document.EntryMail.mail.body, Does.Contain("[[reporter|Maggie]]"));
            Assert.That(document.nodes[4].dialogue.textKey, Is.EqualTo("case.intro"));
            var positions = document.nodes.Select(node => (node.x, node.y)).ToArray();
            Assert.That(CodeCaseGraphLayout.Upgrade(document), Is.False);
            Assert.That(document.nodes.Select(node => (node.x, node.y)), Is.EqualTo(positions));
        }

        [Test]
        public void CardSizesArePersistedInTheCaseFileAndClampedToUsableDimensions()
        {
            var document = new CodeCaseDocument { id = "sized", graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };
            var mail = Node("mail", CaseNodeKind.Mail, 0, 0);
            mail.editorWidth = 490;
            mail.editorHeight = 410;
            document.nodes.Add(mail);
            document.nodes.Add(Node("dialogue", CaseNodeKind.Dialogue, 550, 0));
            CodeCaseDocument loaded = CodeCaseAsset.Read(JsonUtility.ToJson(document));
            Assert.That(loaded.graphLayoutVersion, Is.EqualTo(CodeCaseGraphLayout.CurrentVersion));
            Assert.That(CodeCaseGraphLayout.Size(loaded.EntryMail), Is.EqualTo((490f, 410f)));
            Assert.That(CodeCaseGraphLayout.Size(loaded.nodes[1]), Is.EqualTo(CodeCaseGraphLayout.DefaultSize(CaseNodeKind.Dialogue)));
            loaded.EntryMail.editorWidth = 1;
            loaded.EntryMail.editorHeight = 1;
            Assert.That(CodeCaseGraphLayout.Size(loaded.EntryMail), Is.EqualTo(CodeCaseGraphLayout.MinimumSize(CaseNodeKind.Mail)));
        }

        [Test]
        public void MovingTheConversationEntryDoesNotMoveTheOuterCardOrItsDialogueSteps()
        {
            var document = new CodeCaseDocument { id = "entryLayout", graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };
            CaseNode root = Node("call", CaseNodeKind.Conversation, 100, 200);
            CaseNode step = Node("first", CaseNodeKind.Dialogue, 500, 200);
            step.conversationId = root.id;
            document.nodes.AddRange(new[] { root, step });
            CodeCaseGraphLayout.Move(root, 65, -120, root.id);
            Assert.That(CodeCaseGraphLayout.Position(root), Is.EqualTo((100f, 200f)));
            Assert.That(CodeCaseGraphLayout.Position(root, root.id), Is.EqualTo((165f, 80f)));
            Assert.That(CodeCaseGraphLayout.Position(step, root.id), Is.EqualTo((500f, 200f)));

            CodeCaseDocument loaded = CodeCaseAsset.Read(JsonUtility.ToJson(document));
            CaseNode loadedRoot = loaded.nodes[0], loadedStep = loaded.nodes[1];
            Assert.That(CodeCaseGraphLayout.Position(loadedRoot, loadedRoot.id), Is.EqualTo((165f, 80f)));
            // A move on the parent canvas translates the entire call so its
            // nested relative layout is still unchanged.
            CodeCaseGraphLayout.Move(loadedRoot, -70, 35);
            CodeCaseGraphLayout.Move(loadedStep, -70, 35);
            Assert.That(CodeCaseGraphLayout.Position(loadedRoot), Is.EqualTo((30f, 235f)));
            Assert.That(CodeCaseGraphLayout.Position(loadedRoot, loadedRoot.id), Is.EqualTo((95f, 115f)));
            Assert.That(CodeCaseGraphLayout.Position(loadedStep, loadedRoot.id), Is.EqualTo((430f, 235f)));
        }

        [Test]
        public void PastingInsideAConversationAvoidsTheMovedEntryRatherThanTheOuterCardPosition()
        {
            var source = new CodeCaseDocument { id = "source" };
            CaseNode info = Node("info", CaseNodeKind.Information, 0, 0);
            info.informationId = "someData";
            source.nodes.Add(info);
            var destination = new CodeCaseDocument { id = "destination" };
            CaseNode root = Node("call", CaseNodeKind.Conversation, 0, 0);
            CodeCaseGraphLayout.Move(root, 500, 250, root.id);
            destination.nodes.Add(root);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination,
                CodeCaseGraphClipboard.Copy(source, new[] { info.id }), 500, 250, conversationOwnerId: root.id);
            CaseNode pasted = paste.Nodes.Single();
            Assert.That(pasted.x, Is.EqualTo(500f));
            Assert.That(pasted.y, Is.GreaterThan(250 + CodeCaseGraphLayout.Size(root).Height));
            Assert.That(CodeCaseGraphLayout.Position(root), Is.EqualTo((0f, 0f)));
            Assert.That(pasted.conversationId, Is.EqualTo(root.id));
        }

        [Test]
        public void DialogueCardUsesTheConnectedConversationAndMailUsesThePreviewCalendar()
        {
            var document = new CodeCaseDocument { id = "preview" };
            CaseNode start = Node("start", CaseNodeKind.Conversation, 0, 0);
            start.contactId = "reporter";
            CaseNode first = Node("first", CaseNodeKind.Dialogue, 300, 0);
            CaseNode second = Node("second", CaseNodeKind.Dialogue, 600, 0);
            CaseNode orphan = Node("orphan", CaseNodeKind.Dialogue, 900, 0);
            document.nodes.AddRange(new[] { start, first, second, orphan });
            document.links.Add(new CaseLink { from = "start", to = "first" });
            document.links.Add(new CaseLink { from = "first", to = "second" });
            document.objects.Add(new CaseObject { id = start.contactId, label = "Maggie", schema = "Person" });
            var catalog = new KernelRuntime();
            catalog.ConfigureInitialClock(new GameDateTime(1994, 5, 10, 9));
            var plan = new CodeCaseBranchPlan(document, catalog);
            Assert.That(plan.ConversationFor(first), Is.SameAs(start));
            Assert.That(plan.ConversationFor(second), Is.SameAs(start));
            Assert.That(plan.Label(plan.ConversationFor(second).contactId), Is.EqualTo("Maggie"));
            Assert.That(plan.ConversationFor(orphan), Is.Null);
            Assert.That(plan.MailDateLabel(2), Is.EqualTo("94.05.11 (수)"));
            Assert.That(plan.MailDateLabel(int.MaxValue), Is.Empty);

            document.links.Clear();
            document.links.Add(new CaseLink { from = "first", to = "second" });
            document.links.Add(new CaseLink { from = "second", to = "first" });
            Assert.That(new CodeCaseBranchPlan(document, catalog).ConversationFor(first), Is.Null);
        }

        [Test]
        public void InlineCardEditsCompileIntoTheActualMailAndConversationWithoutLosingReferences()
        {
            var document = new CodeCaseDocument { id = "cardEditing", graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };
            CaseNode mail = Node("mail", CaseNodeKind.Mail, 0, 0);
            CaseNode choice = Node("connect", CaseNodeKind.MailChoice, 420, 0);
            choice.titleKey = "choice.key";
            CaseNode start = Node("start", CaseNodeKind.Conversation, 720, 0);
            start.contactId = "reporter";
            CaseNode line = Node("line", CaseNodeKind.Dialogue, 1060, 0);
            line.dialogue.textKey = "dialogue.key";
            line.dialogue.speakerKey = "speaker.key";
            document.nodes.AddRange(new[] { mail, choice, start, line });
            document.objects.Add(new CaseObject { id = "reporter", schema = "Person", label = "Maggie" });
            document.links.Add(new CaseLink { from = mail.id, to = choice.id });
            document.links.Add(new CaseLink { from = choice.id, to = start.id });
            document.links.Add(new CaseLink { from = start.id, to = line.id });

            mail.mail.body = "신고 ";
            CodeCaseInlineText authoredMail = CodeCaseInlineText.Parse(mail.mail.body);
            CaseInlineEdit inserted = authoredMail.InsertObject(authoredMail.Display.Length, authoredMail.Display.Length, "reporter", "Maggie");
            CaseInlineEdit changed = inserted.Text.ApplyNativeEdit(inserted.Text.Display.Insert(0, "긴급 "), 0, 0, 3, 0);
            Assert.That(CodeCaseCardContent.Write(mail, CaseCardField.MailBody, changed.Text.Source), Is.True);
            Assert.That(ObjectReferenceText.Parse(mail.mail.body).Spans.Single().Id, Is.EqualTo("reporter"));
            Assert.That(CodeCaseCardContent.Write(mail, CaseCardField.Sender, "현장지원부"), Is.True);
            Assert.That(CodeCaseCardContent.Write(mail, CaseCardField.Subject, "새 실종 신고"), Is.True);
            Assert.That(CodeCaseCardContent.Write(mail, CaseCardField.Day, "2"), Is.True);
            Assert.That(CodeCaseCardContent.Write(mail, CaseCardField.Day, "0"), Is.False);
            Assert.That(mail.mail.day, Is.EqualTo(2));
            Assert.That(CodeCaseCardContent.Write(mail, CaseCardField.Day, "1"), Is.True);
            Assert.That(CodeCaseCardContent.Write(choice, CaseCardField.Choice, "신고자 연결"), Is.True);
            Assert.That(CodeCaseCardContent.Write(line, CaseCardField.Speaker, "신고자"), Is.True);
            CodeCaseInlineText speech = CodeCaseInlineText.Parse("수사를 요청합니다. 신고자: ");
            CaseInlineEdit linkedSpeech = speech.InsertObject(speech.Display.Length, speech.Display.Length, "reporter", "Maggie");
            Assert.That(CodeCaseCardContent.Write(line, CaseCardField.Dialogue, linkedSpeech.Text.Source), Is.True);
            Assert.That(ObjectReferenceText.Parse(line.dialogue.text).Spans.Single().Id, Is.EqualTo("reporter"));
            Assert.That(choice.titleKey, Is.EqualTo("choice.key"));
            Assert.That(line.dialogue.textKey, Is.EqualTo("dialogue.key"));
            Assert.That(line.dialogue.speakerKey, Is.EqualTo("speaker.key"));
            Assert.That(CodeCaseCardContent.Write(line, CaseCardField.Subject, "잘못된 필드"), Is.False);

            var runtime = new KernelRuntime();
            CodeCaseCompiler.Install(runtime, new[] { CodeCaseAsset.Read(JsonUtility.ToJson(document)) });
            StoryMail message = runtime.Inbox(Mailbox.Kernel).Single();
            Assert.That(message.sender, Is.EqualTo("현장지원부"));
            Assert.That(message.subject, Is.EqualTo("새 실종 신고"));
            Assert.That(message.body, Is.EqualTo("긴급 신고 [[reporter|Maggie]]"));
            Assert.That(runtime.MailChoiceLabel(message.choices.Single()), Is.EqualTo("신고자 연결"));
            runtime.ReadMail(message.id);
            runtime.ChooseMail(message.id, choice.id);
            runtime.AdvanceTerminalConversation(60);
            Assert.That(runtime.TerminalConversationTranscript(), Does.Contain("신고자").And.Contain("수사를 요청합니다.").And.Contain("Maggie"));
        }

        [Test]
        public void EditingATextResponseKeepsItsTypeAndLocalizationKey()
        {
            CaseNode response = Node("response", CaseNodeKind.Response, 0, 0);
            response.response.result = Datum.Text("before", "response.key");
            Assert.That(CodeCaseCardContent.Write(response, CaseCardField.ResponseText, "after"), Is.True);
            Assert.That(response.response.result.kind, Is.EqualTo(DataKind.Text));
            Assert.That(response.response.result.textKey, Is.EqualTo("response.key"));
            Assert.That(response.response.result.text, Is.EqualTo("after"));
            Assert.That(response.response.result.label, Is.EqualTo("after"));
            response.response.result = Datum.Number(42);
            Assert.That(CodeCaseCardContent.Write(response, CaseCardField.ResponseText, "wrong type"), Is.False);
            Assert.That(response.response.result.number, Is.EqualTo(42));
        }

        private static CaseNode Node(string id, CaseNodeKind kind, float x, float y) => new CaseNode { id = id, kind = kind, x = x, y = y };

        private static bool Overlap(CaseNode left, CaseNode right)
        {
            var a = CodeCaseGraphLayout.Size(left);
            var b = CodeCaseGraphLayout.Size(right);
            return left.x < right.x + b.Width && left.x + a.Width > right.x &&
                left.y < right.y + b.Height && left.y + a.Height > right.y;
        }
    }
}
