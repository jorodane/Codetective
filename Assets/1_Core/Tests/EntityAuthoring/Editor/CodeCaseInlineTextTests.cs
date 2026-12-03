using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests
{
    public sealed class CodeCaseInlineTextTests
    {
        [Test]
        public void ExistingCaseTextKeepsExactCaptionsAndIdsWithPresentationOnlyPadding()
        {
            const string source = "신고: [[reporter|Margaret Maggie Sloan]]과 [[place|전시장]]\n다음 문장.";
            CodeCaseInlineText text = CodeCaseInlineText.Parse(source);
            Assert.That(text.Source, Is.EqualTo(source));
            Assert.That(text.Content.Text, Is.EqualTo("신고: Margaret Maggie Sloan과 전시장\n다음 문장."));
            Assert.That(text.Display, Is.EqualTo("신고: \u00A0Margaret\u00A0Maggie\u00A0Sloan\u00A0과 \u00A0전시장\u00A0\n다음 문장."));
            Assert.That(text.Objects.Select(item => item.Reference.Id), Is.EqualTo(new[] { "reporter", "place" }));
            for (int i = 0; i <= text.Display.Length; i++)
                if (text.IsBoundary(i))
                    Assert.That(text.DisplayPosition(text.ContentPosition(i)), Is.EqualTo(i));
        }

        [Test]
        public void InsertingAnObjectAtTheCaretKeepsTheSurroundingSentence()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("신고: 을 찾습니다. 장소: [[place|전시장]]");
            CaseInlineEdit edit = text.InsertObject(4, 4, "victim", "Victor Hale");
            Assert.That(edit.Text.Source, Is.EqualTo("신고: [[victim|Victor Hale]]을 찾습니다. 장소: [[place|전시장]]"));
            Assert.That(edit.Caret, Is.EqualTo(edit.Text.Objects[0].End));
            Assert.That(edit.Text.Content.Text, Does.Not.Contain("\u00A0"));
        }

        [Test]
        public void LinkingASelectedPhraseUsesTheAuthoredWordingInsteadOfTheObjectName()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("그 사람의 [[place|사무실]]");
            CaseInlineEdit edit = text.InsertObject(0, "그 사람".Length, "reporter", "Maggie");
            Assert.That(edit.Text.Source, Is.EqualTo("[[reporter|그 사람]]의 [[place|사무실]]"));
            Assert.That(edit.Caret, Is.EqualTo(edit.Text.Objects[0].End));
        }

        [Test]
        public void AdjacentIdenticalCaptionsStillHaveIndependentObjectBoundaries()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("[[a|같은 이름]][[b|같은 이름]]");
            CaseInlineObject first = text.Objects[0], second = text.Objects[1];
            Assert.That(first.End, Is.EqualTo(second.Start));
            Assert.That(text.DisplayPosition(first.Reference.End), Is.EqualTo(first.End));
            Assert.That(text.Snap(first.Start + 2, -1), Is.EqualTo(first.Start));
            Assert.That(text.Snap(first.Start + 2, 1), Is.EqualTo(first.End));
            Assert.That(text.SnapSelection(first.Start + 1, first.End - 1), Is.EqualTo((first.Start, first.End)));
            Assert.That(text.SnapSelection(second.End - 1, second.Start + 1), Is.EqualTo((second.End, second.Start)));
            Assert.That(text.TryDeleteObject(first.End, true, out CaseInlineEdit backspace), Is.True);
            Assert.That(backspace.Text.Source, Is.EqualTo("[[b|같은 이름]]"));
            Assert.That(backspace.Caret, Is.EqualTo(0));
            Assert.That(text.TryDeleteObject(second.Start, false, out CaseInlineEdit delete), Is.True);
            Assert.That(delete.Text.Source, Is.EqualTo("[[a|같은 이름]]"));
            Assert.That(delete.Caret, Is.EqualTo(delete.Text.Display.Length));
        }

        [Test]
        public void NativeTypingAroundBlocksMovesReferencesWithoutChangingThem()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("[[a|신고자]]입니다. [[b|신고자]]");
            int at = text.Objects[0].End;
            var edited = text.ApplyNativeEdit(text.Display.Insert(at, " A"), at, at, at + 2, at);
            Assert.That(edited.Text.Source, Is.EqualTo("[[a|신고자]] A입니다. [[b|신고자]]"));
            Assert.That(edited.Caret, Is.EqualTo(at + 2));
            Assert.That(edited.Text.Objects[1].Start, Is.EqualTo(text.Objects[1].Start + 2));

            text = edited.Text;
            edited = text.ApplyNativeEdit(text.Display.Insert(0, "한글 "), 0, 0, 3, 0);
            Assert.That(edited.Text.Source, Is.EqualTo("한글 [[a|신고자]] A입니다. [[b|신고자]]"));
            Assert.That(edited.Text.Objects[0].Start, Is.EqualTo(3));
        }

        [Test]
        public void NativeDeletionOfAnIdenticalAdjacentBlockRemovesTheCorrectId()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("[[a|A]][[b|A]][[c|A]]");
            CaseInlineObject middle = text.Objects[1];
            var edited = text.ApplyNativeEdit(text.Display.Remove(middle.Start, middle.End - middle.Start),
                middle.End, middle.End, middle.Start, middle.End - 1);
            Assert.That(edited.Text.Source, Is.EqualTo("[[a|A]][[c|A]]"));
            Assert.That(edited.Caret, Is.EqualTo(edited.Text.Objects[0].End));
        }

        [Test]
        public void NativePartialDeletionRemovesTheWholeBlockWithoutOrphanPadding()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("앞[[a|Maggie]]뒤");
            int inside = text.Objects[0].Start + 2;
            var edited = text.ApplyNativeEdit(text.Display.Remove(inside, 1), inside + 1, inside + 1, inside, inside);
            Assert.That(edited.Text.Source, Is.EqualTo("앞뒤"));
            Assert.That(edited.Text.Objects, Is.Empty);
            Assert.That(edited.Caret, Is.EqualTo(1));
        }

        [Test]
        public void UnexpectedNativeInsertionInsideABlockSnapsToAnEdge()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("앞[[a|Maggie]]뒤");
            int inside = text.Objects[0].Start + 2;
            var edited = text.ApplyNativeEdit(text.Display.Insert(inside, "!"), inside, inside, inside + 1, inside);
            Assert.That(edited.Text.Source, Is.EqualTo("앞![[a|Maggie]]뒤"));
            Assert.That(edited.Text.Objects.Single().Reference.Id, Is.EqualTo("a"));
        }

        [Test]
        public void SelectingAcrossAChipAndReplacingItCannotLeaveAMalformedReference()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("앞 [[a|Maggie]] 뒤 [[b|Victor]]");
            CaseInlineObject first = text.Objects[0];
            CaseInlineEdit edited = text.Replace(0, first.Start + 2, new ObjectReferenceText("변경"));
            Assert.That(edited.Text.Source, Is.EqualTo("변경 뒤 [[b|Victor]]"));
            Assert.That(edited.Caret, Is.EqualTo(2));
        }

        [Test]
        public void CopyingBlocksPreservesStableReferencesRatherThanEditorPadding()
        {
            CodeCaseInlineText original = CodeCaseInlineText.Parse("앞 [[a|연결 대상]]과 [[b|피해자]] 뒤");
            ObjectReferenceText copy = original.Copy(original.Objects[0].Start + 1, original.Objects[1].End - 1);
            Assert.That(copy.ToSource(), Is.EqualTo("[[a|연결 대상]]과 [[b|피해자]]"));
            Assert.That(copy.Text, Does.Not.Contain("\u00A0"));
            CaseInlineEdit edited = CodeCaseInlineText.Parse("다른 대화: ").Replace(7, 7, copy);
            Assert.That(edited.Text.Source, Is.EqualTo("다른 대화: [[a|연결 대상]]과 [[b|피해자]]"));
        }

        [Test]
        public void RebindingRenamingOrUnlinkingOneBlockLeavesTheOthersUntouched()
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse("[[a|같은 이름]], [[b|같은 이름]]");
            CaseInlineEdit rebound = text.ReplaceObject(text.Objects[1], "c", "같은 이름");
            Assert.That(rebound.Text.Source, Is.EqualTo("[[a|같은 이름]], [[c|같은 이름]]"));
            CaseInlineEdit renamed = rebound.Text.ReplaceObject(rebound.Text.Objects[0], "a", "신고자");
            Assert.That(renamed.Text.Source, Is.EqualTo("[[a|신고자]], [[c|같은 이름]]"));
            Assert.That(renamed.Text.Unlink(renamed.Text.Objects[0]).Text.Source, Is.EqualTo("신고자, [[c|같은 이름]]"));
        }
        [Test]
        public void InlineReferenceClipboardIsPortableJsonAndPlainTextStillCopiesNormally()
        {
            CodeCaseInlineText original = CodeCaseInlineText.Parse("앞 [[person|Maggie Sloan]]과 [[place|현장]] 뒤");
            ObjectReferenceText selection = original.Copy(original.Objects[0].Start, original.Objects[1].End);
            string clipboard = CodeCaseInlineClipboard.Copy(selection);
            Assert.That(clipboard, Does.Contain(CodeCaseInlineClipboard.Format));
            ObjectReferenceText restored = CodeCaseInlineClipboard.Read(clipboard);
            Assert.That(restored.ToSource(), Is.EqualTo(selection.ToSource()));
            Assert.That(restored.Spans.Select(span => span.Id), Is.EqualTo(new[] { "person", "place" }));
            CaseInlineEdit inserted = CodeCaseInlineText.Parse("새 본문: ").Replace(6, 6, restored);
            Assert.That(inserted.Text.Source, Is.EqualTo("새 본문: [[person|Maggie Sloan]]과 [[place|현장]]"));
            Assert.That(CodeCaseInlineClipboard.Copy(new ObjectReferenceText("일반 글자")), Is.EqualTo("일반 글자"));
            Assert.That(CodeCaseInlineClipboard.Read("일반 글자").Spans, Is.Empty);
        }

        [Test]
        public void GraphJsonCannotAccidentallyBeInsertedAsANarrativeTextClipboard()
        {
            var document = new CodeCaseDocument { id = "clipboard" };
            document.nodes.Add(new CaseNode { id = "mail", kind = CaseNodeKind.Mail });
            string graph = CodeCaseGraphClipboard.Copy(document, new[] { "mail" });
            Assert.That(() => CodeCaseInlineClipboard.Read(graph), Throws.TypeOf<CommandException>());
            Assert.That(() => CodeCaseInlineClipboard.Read("{\"format\":\"codetective.case-inline\",\"version\":99}"),
                Throws.TypeOf<CommandException>());
            Assert.That(CodeCaseInlineClipboard.Read("[[person|증인]]").Spans.Single().Id, Is.EqualTo("person"));
        }
    }
}
