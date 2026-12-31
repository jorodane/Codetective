using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests
{
    public sealed class CodeCaseConsultationGraphTests
    {
        [Test]
        public void BookingChangesAndItemOutcomesSurviveGraphEditsWithoutSharingRouteInstances()
        {
            var source = new PatientAppointment { id = "store", patientName = "상담 손님", profileId = "client",
                entryLineId = "offer", dialogue = new[] { new ConsultationLine { id = "offer", sentence = "맡아 주세요.",
                    responses = new[] { "네.", "아뇨." }, responseRoutes = new[]
                    {
                        new ConsultationResponseRoute { exchange = ConsultationExchange.FromGuest, itemId = "badge", remember = "trusted" },
                        new ConsultationResponseRoute()
                    } } } };
            var doc = CodeCaseConsultationGraph.CreateDraft(new[] { source }, "방문");
            var root = doc.nodes.First(n => n.kind == CaseNodeKind.Conversation);
            root.visitRules.profileId = "June";
            root.visitRules.patientName = "June Parker";
            root.visitRules.startMinute = 600;
            root.visitRules.endMinute = 720;
            var created = CodeCaseConsultationGraph.AddAppointment(doc, "next", 660, 500, 0);
            var step = doc.nodes.Single(n => n.id == "offer");
            step.consultationLine.responseRoutes[0].itemId = "nightPass";
            step.dialogueStep.answers[0].endConversation = true;
            Assert.Throws<CommandException>(() => CodeCaseConsultationGraph.BuildAppointments(doc, new[] { source }, scheduled: true));
            created.visitRules.startMinute = 780;
            var built = CodeCaseConsultationGraph.BuildAppointments(doc, new[] { source }, scheduled: true);
            Assert.That(built.Length, Is.EqualTo(2));
            Assert.That(built[0].profileId, Is.EqualTo("June"));
            Assert.That(built[0].patientName, Is.EqualTo("June Parker"));
            Assert.That(built[0].BookingEndMinute, Is.EqualTo(720));
            Assert.That(built[1].startMinute, Is.EqualTo(780));
            Assert.That(source.dialogue[0].responseRoutes[0].itemId, Is.EqualTo("badge"));
            var route = built[0].dialogue.Single().responseRoutes[0];
            Assert.That(route.exchange, Is.EqualTo(ConsultationExchange.FromGuest));
            Assert.That(route.itemId, Is.EqualTo("nightPass"));
            Assert.That(route.remember, Is.EqualTo("trusted"));
            Assert.That(route.endConsultation, Is.True);
            Assert.Throws<CommandException>(() => CodeCaseConsultationGraph.BuildPool(doc));
            step.consultationLine.responseRoutes[1] = route.Copy();
            Assert.Throws<CommandException>(() => CodeCaseConsultationGraph.BuildAppointments(doc, new[] { source }));
        }

        [Test]
        public void PreviewUsesRealChoiceChecksAndIsolatedTiming()
        {
            var source = new PatientAppointment { id = "returnVisit", startMinute = 780, afterConversation = "earlier",
                arrivalDelaySeconds = 3, dialogue = new[] { new ConsultationLine { sentence = "받으러 왔어요.",
                    responses = new[] { "드릴게요.", "잠시만요." }, responseRoutes = new[]
                    {
                        new ConsultationResponseRoute { exchange = ConsultationExchange.ToGuest, itemId = "nightPass", remember = "back" },
                        new ConsultationResponseRoute()
                    } } } };
            var preview = CodeCaseConsultationGraph.Preview(source, id => "통근증");
            Assert.That(preview.CurrentAppointment.phase, Is.EqualTo(VisitPhase.Arriving));
            preview.AdvanceVisitPresentation(preview.CurrentAppointment.id, VisitPhase.Arriving);
            Assert.That(preview.ConsultationChoiceDenial(0), Is.Not.Null);
            preview.ReceiveNewItem("nightPass");
            Assert.That(preview.ConsultationChoiceDenial(0, "nightPass"), Is.Null);
            preview.ReplyToConsultationChoice(0, "nightPass");
            Assert.That(preview.GetTrigger("back"), Is.True);
            Assert.That(preview.ClinicItemIds(), Is.Empty);
            Assert.That(source.afterConversation, Is.EqualTo("earlier"));
            Assert.That(source.arrivalDelaySeconds, Is.EqualTo(3));
            var second = CodeCaseConsultationGraph.Preview(source, id => "통근증");
            second.AdvanceVisitPresentation(second.CurrentAppointment.id, VisitPhase.Arriving);
            second.Tick(60);
            Assert.That(second.GetTrigger("back"), Is.False);
            Assert.That(second.CurrentAppointment.outcome, Is.EqualTo(VisitOutcome.ReservationEnd));
        }

        private static ConsultationEpisode LegacyEpisode() => new ConsultationEpisode
        {
            id = "regular", lines = new[]
            {
                new ConsultationLine { sentence = "안녕하세요." },
                new ConsultationLine { sentence = "어떻게 생각하세요?", responses = new[] { "그렇군요.", "글쎄요." } },
                new ConsultationLine { sentence = "다음에도 올게요." }
            }
        };

        [Test]
        public void LegacyEpisodesOpenAsEditableGraphsAndBothOriginalChoicesStillConverge()
        {
            CodeCaseDocument doc = CodeCaseConsultationGraph.CreateDraft(new[] { LegacyEpisode() }, "Regular stories");
            CaseNode root = doc.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode[] steps = CodeCaseConversationGraph.Members(doc, root.id);
            Assert.That(steps.Length, Is.EqualTo(3));
            Assert.That(CodeCaseCardContent.Read(steps[1], CaseCardField.ConsultationChoice, 0), Is.EqualTo("그렇군요."));
            Assert.That(CodeCaseCardContent.Write(steps[1], CaseCardField.ConsultationChoice, "생각해볼게요.", 1), Is.True);
            Assert.That(CodeCaseCardContent.Write(steps[2], CaseCardField.Dialogue, "또 뵙겠습니다."), Is.True);
            ConsultationEpisode built = CodeCaseConsultationGraph.BuildPool(doc).Single();
            Assert.That(built.entryLineId, Is.EqualTo(steps[0].id));
            Assert.That(built.lines[1].responses, Is.EqualTo(new[] { "그렇군요.", "생각해볼게요." }));
            Assert.That(ConsultationFlow.Next(built.lines, built.entryLineId, 1, 0), Is.EqualTo(2));
            Assert.That(ConsultationFlow.Next(built.lines, built.entryLineId, 1, 1), Is.EqualTo(2));
            Assert.That(built.lines[2].sentence, Is.EqualTo("또 뵙겠습니다."));
            CodeCaseGraphLayout.Move(root, 65, 120, root.id);
            CodeCaseGraphLayout.Move(steps[1], -20, 80, root.id);
            CodeCaseDocument reopened = CodeCaseConsultationGraph.CreateDraft(new[] { built }, "Regular stories",
                CodeCaseGraphLayout.Capture(doc));
            Assert.That(CodeCaseGraphLayout.Position(reopened.nodes.Single(node => node.id == root.id), root.id),
                Is.EqualTo(CodeCaseGraphLayout.Position(root, root.id)));
            Assert.That(CodeCaseGraphLayout.Position(reopened.nodes.Single(node => node.id == steps[1].id)),
                Is.EqualTo(CodeCaseGraphLayout.Position(steps[1])));
            root.consultationKey = "renamed";
            reopened = CodeCaseConsultationGraph.CreateDraft(CodeCaseConsultationGraph.BuildPool(doc), "Regular stories",
                CodeCaseGraphLayout.Capture(doc));
            CaseNode renamed = reopened.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            Assert.That(CodeCaseGraphLayout.Position(renamed, renamed.id), Is.EqualTo(CodeCaseGraphLayout.Position(root, root.id)));
        }

        [TestCase(2)]
        [TestCase(9)]
        public void TheEditorCanCreateAnEpisodeAndCompileDistinctAnswerRoutes(int count)
        {
            CodeCaseDocument doc = CodeCaseConsultationGraph.CreateDraft(Array.Empty<ConsultationEpisode>(), "New pool");
            CaseNode root = CodeCaseConsultationGraph.AddEpisode(doc, "test", 100, 200);
            CaseNode question = CodeCaseConversationGraph.Members(doc, root.id).Single();
            question.consultationLine.responses = Enumerable.Range(1, count).Select(index => "응답 " + index).ToArray();
            var extra = new CaseNode { id = "extra", kind = CaseNodeKind.Dialogue, consultationNode = true, conversationId = root.id };
            extra.dialogueStep = new TerminalConversationStep { id = extra.id, lines = new[] { new TerminalDialogueLine { text = "추가 진술" } } };
            doc.nodes.Add(extra);
            question.dialogueStep.answers = Enumerable.Range(1, count).Select(index => new TerminalAnswer
                { key = "a" + index, endConversation = index != count, nextStepId = index == count ? extra.id : "" }).ToArray();
            Assert.That(CodeCaseCardContent.Write(question, CaseCardField.ConsultationChoice, "계속하기", count - 1), Is.True);
            Assert.That(CodeCaseCardContent.Write(question, CaseCardField.ConsultationChoice, "없는 응답", count), Is.False);
            Assert.That(CodeCaseCardContent.Read(question, CaseCardField.ConsultationChoice, 0), Is.EqualTo("응답 1"));
            Assert.That(CodeCaseGraphLayout.Size(question).Height, Is.GreaterThanOrEqualTo(
                CodeCaseGraphLayout.ConsultationSpeechMinHeight + count * CodeCaseGraphLayout.ConsultationChoiceRowHeight));
            ConsultationEpisode episode = CodeCaseConsultationGraph.BuildPool(doc).Single();
            Assert.That(episode.lines[0].ResponseCount, Is.EqualTo(count));
            Assert.That(CodeCaseConsultationGraph.AnswerLabel(question, "a" + count), Is.EqualTo("계속하기"));
            Assert.That(ConsultationFlow.Next(episode.lines, episode.entryLineId, 0, 0), Is.EqualTo(episode.lines.Length));
            Assert.That(ConsultationFlow.Next(episode.lines, episode.entryLineId, 0, count - 1), Is.EqualTo(1));
        }

        [Test]
        public void ScheduledConsultationEditingKeepsTheBookingAndClueMetadata()
        {
            var appointment = new PatientAppointment { id = "scripted", title = "예약 제목", profileId = "client",
                startMinute = 660, endMinute = 720, description = "예약 내용", beforeAssignment = true,
                dialogue = new[] { new ConsultationLine { sentence = "첫 이야기", keyword = "단서", fact = "clue", dataName = "variable", kind = DataKind.Statement } } };
            appointment.onCompleted.triggers = new[] { new TriggerValue { id = "done", value = true } };
            var other = new PatientAppointment { id = "pool", episodePoolId = "regularTalk", startMinute = 540, arrivalDelaySeconds = 3 };
            CodeCaseDocument doc = CodeCaseConsultationGraph.CreateDraft(new[] { appointment, other }, "Day one");
            CaseNode root = doc.nodes.Single(node => node.consultationKey == appointment.id);
            CaseNode line = CodeCaseConversationGraph.Members(doc, root.id).Single();
            CodeCaseCardContent.Write(line, CaseCardField.Dialogue, "수정한 이야기");
            root.consultationGreeting = "새 입실 인사";
            root.consultationArrivalDelaySeconds = 1.5;
            PatientAppointment[] built = CodeCaseConsultationGraph.BuildAppointments(doc, new[] { appointment, other });
            Assert.That(built[0].arrivalDelaySeconds, Is.EqualTo(1.5));
            Assert.That(built[1].arrivalDelaySeconds, Is.EqualTo(3));
            Assert.That(built[0].dialogue.Single().sentence, Is.EqualTo("수정한 이야기"));
            Assert.That(built[0].dialogue.Single().fact, Is.EqualTo("clue"));
            Assert.That(built[0].dialogue.Single().dataName, Is.EqualTo("variable"));
            Assert.That(built[0].dialogue.Single().kind, Is.EqualTo(DataKind.Statement));
            Assert.That(built[0].greeting, Is.EqualTo("새 입실 인사"));
            Assert.That(built[0].startMinute, Is.EqualTo(660));
            Assert.That(built[0].endMinute, Is.EqualTo(720));
            Assert.That(built[0].description, Is.EqualTo(appointment.description));
            Assert.That(built[0].onCompleted.triggers.Single().id, Is.EqualTo("done"));
            Assert.That(built[1].episodePoolId, Is.EqualTo("regularTalk"));
            Assert.That(built[1].dialogue, Is.Empty);
            Assert.That(appointment.dialogue.Single().sentence, Is.EqualTo("첫 이야기"));
        }

        [TestCase(2)]
        [TestCase(8)]
        public void CopyingCounselingLinesRemapsTheirChoiceTargetsAndKeepsTheCaptions(int count)
        {
            CodeCaseDocument source = CodeCaseConsultationGraph.CreateDraft(new[] { LegacyEpisode() }, "Source");
            CaseNode root = source.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode[] steps = CodeCaseConversationGraph.Members(source, root.id);
            steps[1].consultationLine.responses = Enumerable.Range(1, count).Select(index => "응답 " + index).ToArray();
            steps[1].dialogueStep.answers = Enumerable.Range(1, count).Select(index => new TerminalAnswer
                { key = "a" + index, nextStepId = index == count ? steps[2].id : "" }).ToArray();
            CodeCaseDocument destination = CodeCaseConsultationGraph.CreateDraft(new[] { LegacyEpisode() }, "Destination");
            destination.id = "destination";
            CaseNode target = destination.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination,
                CodeCaseGraphClipboard.Copy(source, steps.Skip(1).Select(node => node.id)), 500, 400, conversationOwnerId: target.id);
            Assert.That(paste.Nodes.All(node => node.consultationNode && node.conversationId == target.id), Is.True);
            CaseNode question = paste.Nodes.Single(node => node.consultationLine.ResponseCount == count);
            CaseNode reply = paste.Nodes.Single(node => node != question);
            Assert.That(question.dialogueStep.answers.Length, Is.EqualTo(count));
            Assert.That(question.dialogueStep.answers[count - 1].nextStepId, Is.EqualTo(reply.id));
            Assert.That(question.consultationLine.responses, Is.EqualTo(steps[1].consultationLine.responses));
        }

        [Test]
        public void MotionIdsAreEditableAndSurviveCompilationAndGraphClipboard()
        {
            ConsultationEpisode episode = LegacyEpisode();
            episode.lines[1].motionId = "seat_adjust";
            episode.lines[1].emotion = ConsultationEmotion.Curious;
            CodeCaseDocument source = CodeCaseConsultationGraph.CreateDraft(new[] { episode }, "Source");
            CaseNode root = source.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseNode[] steps = CodeCaseConversationGraph.Members(source, root.id);
            Assert.That(CodeCaseCardContent.Read(steps[1], CaseCardField.ConsultationMotion), Is.EqualTo("seat_adjust"));
            Assert.That(CodeCaseCardContent.Write(steps[1], CaseCardField.ConsultationMotion, "look_around"), Is.True);
            Assert.That(CodeCaseConsultationGraph.BuildPool(source).Single().lines[1].motionId, Is.EqualTo("look_around"));
            CodeCaseDocument destination = CodeCaseConsultationGraph.CreateDraft(new[] { LegacyEpisode() }, "Destination");
            destination.id = "destination";
            CaseNode target = destination.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(destination,
                CodeCaseGraphClipboard.Copy(source, steps.Skip(1).Select(node => node.id)), 100, 200, conversationOwnerId: target.id);
            Assert.That(paste.Nodes.Single(node => node.consultationLine.ResponseCount > 0).consultationLine.motionId, Is.EqualTo("look_around"));
            Assert.That(paste.Nodes.Single(node => node.consultationLine.ResponseCount > 0).consultationLine.emotion,
                Is.EqualTo(ConsultationEmotion.Curious));
            Assert.That(CodeCaseConsultationGraph.BuildPool(source).Single().lines[1].emotion, Is.EqualTo(ConsultationEmotion.Curious));
            Assert.That(episode.lines[1].motionId, Is.EqualTo("seat_adjust"));
            var appointment = new PatientAppointment { id = "appt", dialogue = episode.lines };
            CodeCaseDocument scheduled = CodeCaseConsultationGraph.CreateDraft(new[] { appointment }, "Appointment");
            Assert.That(CodeCaseConsultationGraph.BuildAppointments(scheduled, new[] { appointment }).Single().dialogue[1].motionId,
                Is.EqualTo("seat_adjust"));
        }
    }
}
