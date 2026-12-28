using System;
using System.Linq;
using Codetective.Operations;
using Codetective.Terminal;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class TerminalConversationTests
    {
        private static TerminalDialogueLine Line(string text, double speed = 1000) => new TerminalDialogueLine { text = text, charactersPerSecond = speed, pauseAfter = 0 };
        private static TerminalConversationDefinition Definition(TerminalGoalKind goal = TerminalGoalKind.Help) => new TerminalConversationDefinition {
            id = "tutorial", requiredMailRead = "intro", skipIfMailAlreadyReadOnExistingSave = true, speaker = "Operator", steps = new[] { new TerminalConversationStep { id = "first", lines = new[] { Line("Welcome {slot}. Enter {command}.") },
                goal = new TerminalCommandGoal { kind = goal, targetId = "hq", operation = "checkComms" } },
                new TerminalConversationStep { id = "end", lines = new[] { Line("Done.") } } },
            forgivingReplies = new[] { Line("Forgiven once: {command}"), Line("Forgiven twice: {command}") }, angryReplies = new[] { Line("Kernel. Follow {command}.", 2) },
            onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "tutorial.complete", value = true } } } };
        private static KernelRuntime World(TerminalConversationDefinition definition = null, bool start = true)
        {
            KernelRuntime r = ClinicScenario.Create(); r.RegisterMail(new StoryMail { id = "intro", mailbox = Mailbox.Kernel, subject = "Assignment", requiresAcceptance = true });
            r.RegisterTerminalConversation(definition ?? Definition());
            if (start) { r.ReadMail("intro"); r.EnterTerminalPage("kernel"); }
            return r;
        }
        private static void Listen(KernelRuntime r) => r.AdvanceTerminalConversation(1000);

        [Test]
        public void ReopeningTheKernelKeepsTheFarewellUntilLeaveEvenWhenAnotherLessonIsReady()
        {
            var first = Definition();
            first.keepEndScreen = true;
            var runtime = World(first);
            var second = Definition();
            second.id = "followup";
            runtime.RegisterTerminalConversation(second);
            Listen(runtime);
            Assert.That(runtime.Execute("help").Success, Is.True);
            Listen(runtime);
            runtime.EnterTerminalPage("kernel");
            Assert.That(runtime.TerminalEndedConnectionId, Is.EqualTo(first.id));
            Assert.That(runtime.LeaveEndedConnection(first.id), Is.True);
            runtime.EnterTerminalPage("kernel");
            Assert.That(runtime.TerminalConversationId, Is.EqualTo(second.id));
            Assert.That(runtime.TerminalConversationActive, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DelayedClientArrivesEvenIfTheCompletedCallIsStillOnScreen(bool leave)
        {
            KernelRuntime Create()
            {
                var definition = Definition();
                definition.keepEndScreen = true;
                var runtime = World(definition);
                runtime.RegisterClinicDay(new ClinicDayPlan { appointments = new[] {
                    new PatientAppointment { id = "first", afterConversation = definition.id, arrivalDelaySeconds = 3 }
                } });
                runtime.InitializeClinicDay();
                return runtime;
            }

            var r = Create();
            r.AdvanceArrivalDelay(60);
            Listen(r);
            string contact = r.TerminalConsolePageKey;
            Assert.That(r.Execute("help").Success, Is.True);
            Listen(r);
            Assert.That(r.TerminalConversationActive, Is.False);
            Assert.That(r.TerminalConversationPausesWorld, Is.False);
            Assert.That(r.TerminalEndedConnectionId, Is.EqualTo("tutorial"));
            Assert.That(r.TerminalConsolePageKey, Is.EqualTo(contact));
            Assert.That(r.TerminalConsoleTranscript().Text, Does.Contain("Done."));
            Assert.That(r.LeaveEndedConnection("other"), Is.False);
            if (leave) Assert.That(r.LeaveEndedConnection("tutorial"), Is.True);
            r.AdvanceArrivalDelay(1.5);
            r.Tick(10);
            Assert.That(r.Minute, Is.EqualTo(540));
            Assert.That(r.CurrentAppointment, Is.Null);
            Assert.That(r.CanWaitForNextAppointment, Is.False);

            var restored = Create();
            restored.Restore(r.Capture());
            Assert.That(restored.TerminalConsolePageKey, Is.EqualTo(leave ? KernelRuntime.GeneralConsolePage : contact));
            restored.AdvanceArrivalDelay(1.49);
            restored.Tick(1);
            Assert.That(restored.CurrentAppointment, Is.Null);
            restored.AdvanceArrivalDelay(0.02);
            restored.Tick(1);
            Assert.That(restored.CurrentAppointment.phase, Is.EqualTo(VisitPhase.Arriving));
            Assert.That(restored.LeaveEndedConnection("tutorial"), Is.EqualTo(!leave));
            Assert.That(restored.TerminalConsolePageKey, Is.EqualTo(KernelRuntime.GeneralConsolePage));
            Assert.That(restored.TerminalConsoleTranscript().Text, Does.Not.Contain("Done."));
            Assert.That(restored.TerminalConversationCompleted, Is.True);
        }

        [Test]
        public void IncomingConnectionWaitsForMailConfirmationAndRedialsTheSavedLineAfterDisconnecting()
        {
            TerminalConversationDefinition definition = Definition();
            definition.connectionMode = TerminalConnectionMode.Incoming;
            definition.requiredMailRead = "";
            definition.requiredMailAccepted = "intro";
            definition.replacesStartupGuide = true;
            definition.redialSeconds = 3;
            KernelRuntime runtime = World(definition, false);
            runtime.DeferDayMailUntilIntro();
            Assert.That(runtime.TerminalIncomingConnectionId, Is.Null);
            runtime.MarkDayIntroSeen(5);
            Assert.That(runtime.Inbox(Mailbox.Kernel), Is.Empty);
            Assert.That(runtime.TerminalIncomingConnectionId, Is.Null);
            runtime.AdvanceDayMailDelay(5);
            runtime.ReadMail("intro");
            Assert.That(runtime.TerminalIncomingConnectionId, Is.Null);
            runtime.Tick(5);
            Assert.That(runtime.Minute, Is.EqualTo(540));
            runtime.AcceptMail("intro");
            Assert.That(runtime.TerminalIncomingConnectionId, Is.EqualTo("tutorial"));
            runtime.EnterTerminalPage("kernel");
            Assert.That(runtime.TerminalConversationActive, Is.False);
            Assert.That(runtime.AcceptTerminalConnection("wrong"), Is.False);
            Assert.That(runtime.AcceptTerminalConnection("tutorial"), Is.True);
            Assert.That(runtime.TerminalIncomingConnectionId, Is.Null);
            const string connected = "→ 연결 시작 (Operator)";
            const string disconnected = "← 연결 종료 (Operator)";

            runtime.AdvanceTerminalConversation(0.006);
            string line = runtime.TerminalConversationTranscript();
            Assert.That(runtime.DisconnectTerminalConversation("tutorial"), Is.True);
            Assert.That(runtime.TerminalLineInProgress, Is.False);
            Assert.That(runtime.TerminalConversationForConsole().Text, Is.EqualTo(connected + "\n\n" + disconnected));
            runtime.AdvanceTerminalConversation(100);
            runtime.AdvanceTerminalRedial(1);
            Assert.That(runtime.TerminalIncomingConnectionId, Is.Null);
            KernelRuntime restored = World(definition, false);
            restored.Restore(runtime.Capture());
            Assert.That(restored.TerminalConversationPausesWorld, Is.True);
            Assert.That(restored.AcceptTerminalConnection("tutorial"), Is.False);
            restored.AdvanceTerminalRedial(2);
            Assert.That(restored.AcceptTerminalConnection("tutorial"), Is.True);
            Assert.That(restored.TerminalConversationTranscript(), Is.EqualTo(line));
            Assert.That(restored.TerminalConversationForConsole().Text, Does.StartWith(connected + "\n\n" + disconnected + "\n\n" + connected + "\n\nWelcom▌"));
            Listen(restored);
            Assert.That(restored.Execute("help").Success, Is.True);
            Listen(restored);
            Assert.That(restored.GetTrigger("tutorial.complete"), Is.True);
            Assert.That(restored.TerminalIncomingConnectionId, Is.Null);
            Assert.That(restored.TerminalConversationForConsole().Text, Does.EndWith("Done.\n\n" + disconnected));
        }

        [Test]
        public void ConsoleTranscriptOmitsTheRepeatedContactAndKeepsSpeakerAndObjectReferences()
        {
            TerminalConversationDefinition definition = Definition();
            TerminalDialogueLine alternate = Line("Contact me later.");
            alternate.speaker = "Secretariat";
            definition.steps[0].lines = new[] { Line("Open [[hq|headquarters]]."), alternate };
            KernelRuntime runtime = World(definition);
            runtime.DisplayLanguage = "en";
            Listen(runtime);
            ExecutionResult result = runtime.Execute("help");
            Listen(runtime);

            TerminalTranscript transcript = runtime.TerminalConversationForConsole();
            Assert.That(transcript.Text, Does.StartWith("→ Connection started (Operator)\n\nOpen headquarters.\n\n[Secretariat] Contact me later.")
                .And.Contain("> help\n" + result.Message).And.EndWith("← Connection ended (Operator)").And.Not.Contain("[Operator]"));
            Assert.That(runtime.TerminalConversationTranscript(), Does.Contain("[Operator] Open headquarters."));
            Assert.That(transcript.Responses.Single().Start, Is.EqualTo(transcript.Text.IndexOf("> help\n", StringComparison.Ordinal) + "> help\n".Length));
            Assert.That(transcript.Responses.Single().Length, Is.EqualTo(result.Message.Length));
            ObjectReferenceSpan link = transcript.Content.Spans.Single();
            Assert.That(link.Id, Is.EqualTo("hq"));
            Assert.That(transcript.Text.Substring(link.Start, link.Length), Is.EqualTo("headquarters"));
        }

        [Test]
        public void OnlyAuthoredCommandExamplesAreStyledAndFramesGrowWithTheTypewriter()
        {
            TerminalConversationDefinition definition = Definition();
            definition.steps[0].lines = new[] { Line("The word help, [[hq|HQ]], and {slot}. Enter {command} or type {slot} =", 1) };
            KernelRuntime runtime = World(definition);
            const string lead = "The word help, HQ, and practice. Enter ";
            runtime.AdvanceTerminalConversation(lead.Length + 2.1);

            TerminalTranscript typing = runtime.TerminalConversationForConsole();
            int spokenStart = typing.Text.IndexOf(lead, StringComparison.Ordinal);
            Assert.That(typing.Text, Does.EndWith(lead + "he▌"));
            Assert.That(typing.CommandExamples, Is.EqualTo(new[] { (spokenStart + lead.Length, 2) }));
            Assert.That(typing.Dialogue, Is.EqualTo(new[] { (spokenStart, lead.Length + 2) }));
            Assert.That(typing.Content.Spans.Single().Id, Is.EqualTo("hq"));

            Listen(runtime);
            TerminalTranscript complete = runtime.TerminalConversationForConsole();
            Assert.That(complete.CommandExamples.Select(range => complete.Text.Substring(range.Start, range.Length)),
                Is.EqualTo(new[] { "help", "practice =" }));
        }

        [Test]
        public void AnOutgoingConversationConnectsOnlyOnRequestAndCanBeResumedWithoutRedial()
        {
            TerminalConversationDefinition definition = Definition();
            definition.connectionMode = TerminalConnectionMode.Outgoing;
            definition.speaker = "[[client|Witness]]";
            definition.contactId = "client";
            KernelRuntime runtime = World(definition, false);
            Assert.That(runtime.TryPlaceTerminalCall("tutorial"), Is.False);
            runtime.ReadMail("intro"); runtime.EnterTerminalPage("kernel");
            Assert.That(runtime.TerminalConversationActive, Is.False);
            Assert.That(runtime.TryPlaceTerminalCall("tutorial"), Is.True);
            TerminalContact contact = runtime.ContactForTerminalConversation("tutorial");
            Assert.That(contact.Name, Is.EqualTo("Witness"));
            Assert.That(contact.ProfileId, Is.EqualTo("client"));
            Assert.That(runtime.DisconnectTerminalConversation("tutorial"), Is.True);
            runtime.AdvanceTerminalRedial(60);
            Assert.That(runtime.TerminalIncomingConnectionId, Is.Null);
            Assert.That(runtime.TerminalReconnectId, Is.EqualTo("tutorial"));
            Assert.That(runtime.ResumeTerminalConnection("tutorial"), Is.True);
            Assert.That(runtime.TerminalConversationActive, Is.True);
        }

        [Test]
        public void ManualDialogueWaitsOnTheCurrentLineAfterTypingAndAfterLoading()
        {
            TerminalConversationDefinition definition = Definition();
            definition.advanceWithEnter = true;
            definition.steps[0].lines = new[] { Line("First message", 2), Line("Second message", 2) };
            KernelRuntime runtime = World(definition);

            Assert.That(runtime.TerminalLineUsesEnter, Is.True);
            Assert.That(runtime.ContinueTerminalLine(), Is.True, "Enter during typing reveals the current line.");
            Assert.That(runtime.TerminalConversationTranscript(), Does.Contain("First message").And.Not.Contain("Second message"));
            runtime.AdvanceTerminalConversation(1000);
            Assert.That(runtime.TerminalLineInProgress, Is.True);
            Assert.That(runtime.Execute("note = 1").Success, Is.True);
            Assert.That(runtime.ConversationProgress("tutorial").deviations, Is.Zero);

            KernelRuntime restored = World(definition, false);
            restored.Restore(runtime.Capture());
            Assert.That(restored.TerminalConversationTranscript(), Is.EqualTo(runtime.TerminalConversationTranscript()));
            Assert.That(restored.ContinueTerminalLine(), Is.True);
            Assert.That(restored.TerminalLineUsesEnter, Is.False);
            restored.AdvanceTerminalConversation(8);
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Second message"));
            Assert.That(restored.TerminalLineInProgress, Is.False);
            Assert.That(restored.ContinueTerminalLine(), Is.False);
            Assert.That(restored.Execute("help").Success, Is.True);
        }

        [Test]
        public void ABriefReceptionBetweenLinesSurvivesSavingAndDoesNotBlockCommands()
        {
            TerminalConversationDefinition definition = Definition();
            definition.advanceWithEnter = true;
            definition.steps[0].lines = new[] { Line("First message"), Line("Second message", 10) };
            KernelRuntime runtime = World(definition);
            Listen(runtime);
            Assert.That(runtime.ContinueTerminalLine(), Is.True);
            Assert.That(runtime.TerminalConversationTranscript(), Does.Contain("수신중..").And.Not.Contain("Second message"));
            Assert.That(runtime.Execute("note = 1").Success, Is.True);
            runtime.AdvanceTerminalConversation(0.2);

            KernelRuntime restored = World(definition, false);
            restored.Restore(runtime.Capture());
            restored.DisplayLanguage = "en";
            Assert.That(restored.ContinueTerminalLine(), Is.True);
            restored.AdvanceTerminalConversation(10, visible: false);
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Receiving..").And.Not.Contain("Second message"));
            restored.AdvanceTerminalConversation(0.3);
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("[Operator] ▌").And.Not.Contain("Receiving.."));
            Listen(restored);
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Second message").And.Contain("> note = 1"));
        }

        [Test]
        public void SavedReportNotificationsDoNotAppearInTheKernelConversation()
        {
            KernelRuntime runtime = World();
            Assert.That(runtime.Execute("note = \"[보고] 명령으로 얻은 내용\"").Success, Is.True);
            KernelSnapshot snapshot = runtime.Capture();
            snapshot.terminalConversations.Single().log.Add(new TerminalConversationLog { text = "[보고] 메일 확인", complete = true });

            KernelRuntime restored = World(start: false);
            restored.Restore(snapshot);
            Listen(restored);
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Welcome").And.Contain("\n\n[보고] 명령으로 얻은 내용").And.Not.Contain("메일 확인"));
        }

        [Test]
        public void AnEarlyTutorialCommandCountsAfterTheAuthoredLinesAreReadEvenAfterLoading()
        {
            TerminalConversationDefinition definition = Definition();
            definition.advanceWithEnter = true;
            definition.steps[0].lines = new[] { Line("First message", 2), Line("Second message", 2) };
            KernelRuntime runtime = World(definition);
            runtime.AdvanceTerminalConversation(1);

            Assert.That(runtime.Execute("help").Success, Is.True);
            Assert.That(runtime.ConversationProgress("tutorial").stepId, Is.EqualTo("first"));
            Assert.That(runtime.TerminalConversationTranscript(), Does.Contain("Fi▌").And.Not.Contain("Second message"));
            KernelRuntime restored = World(definition, false);
            restored.Restore(runtime.Capture());

            Assert.That(restored.TerminalLineUsesEnter, Is.False);
            Listen(restored);
            // The instruction already has its command; remaining dialogue
            // is revealed without asking the player to acknowledge it again.
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Second message"));
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Done."));
            Assert.That(restored.GetTrigger("tutorial.complete"), Is.True);
            Assert.That(restored.ContinueTerminalLine(), Is.False);
        }

        private static TerminalConversationDefinition QuestionDefinition()
        {
            TerminalConversationDefinition definition = Definition();
            definition.steps[0] = new TerminalConversationStep
            {
                id = "question",
                lines = new[] { Line("Will you take the oath?") },
                answers = new[]
                {
                    new TerminalAnswer { key = "y", reply = new[] { Line("Accepted.", 4) },
                        effects = new StoryEffects { triggers = new[] { new TriggerValue { id = "oath.yes", value = true } } } },
                    new TerminalAnswer { key = "n", reply = new[] { Line("Declined.", 4) },
                        effects = new StoryEffects { triggers = new[] { new TriggerValue { id = "oath.no", value = true } } } }
                }
            };
            definition.steps[0].lines[0].speaker = "Secretariat";
            return definition;
        }

        [Test]
        public void ManualDialogueHandsOffToAnswersWithoutAnExtraEnter()
        {
            TerminalConversationDefinition definition = QuestionDefinition();
            definition.advanceWithEnter = true;
            definition.steps[0].lines[0].pauseAfter = 10;
            KernelRuntime runtime = World(definition);

            Assert.That(runtime.TerminalLineInProgress, Is.True);
            Assert.That(runtime.TerminalLineUsesEnter, Is.False);
            runtime.AdvanceTerminalConversation(0.1);
            Assert.That(runtime.TerminalAwaitingAnswer, Is.True);
            Assert.That(runtime.Execute("y").Success, Is.True);

            runtime.AdvanceTerminalConversation(10);
            Assert.That(runtime.TerminalLineUsesEnter, Is.True, "The reply leads into another line of dialogue.");
            Assert.That(runtime.ContinueTerminalLine(), Is.True);
            Listen(runtime);
            Assert.That(runtime.GetTrigger("tutorial.complete"), Is.True);
        }

        [Test]
        public void QuestionsUseTheNormalCommandInputAndNeverChooseAnAnswerFromAnEmptyArgument()
        {
            KernelRuntime r = World(QuestionDefinition());
            var terminal = new TerminalSession(r);
            Assert.That(terminal.Complete("ans"), Is.Empty);
            Assert.That(r.Execute("answer y").Success, Is.False);
            Assert.That(r.Execute("y").Success, Is.False);
            Listen(r);

            Assert.That(r.TerminalConversationTranscript(), Does.Contain("[Secretariat] Will you take the oath?").And.Contain("대답> [y][n]"));
            Assert.That(terminal.Complete("ans").Single().ReplacementText, Is.EqualTo("answer "));
            Assert.That(terminal.Complete("answer "), Is.Empty);
            Assert.That(terminal.Complete("대답 Y"), Is.Empty);
            Assert.That(r.Execute("answer").Success, Is.False);
            Assert.That(r.Execute("answer maybe").Success, Is.False);
            Assert.That(r.Execute("maybe").Success, Is.False);
            Assert.That(r.Execute("answer = 7;").Success, Is.True);
            Assert.That(r.Execute("answer = 9;").Success, Is.True);
            Assert.That(r.Data["answer"].value.number, Is.EqualTo(9));
            Assert.That(r.TerminalAwaitingAnswer, Is.True);
            Assert.That(r.ConversationProgress("tutorial").deviations, Is.Zero);

            Assert.That(r.Execute("n = hq;").Success, Is.True);
            Assert.That(terminal.Complete("n"), Is.Empty, "A reference must not autocomplete over a complete answer.");
            Assert.That(r.Execute("n").Success, Is.True);
            Listen(r);
            Assert.That(r.GetTrigger("oath.no"), Is.True);
            Assert.That(r.Execute("n").Value.id, Is.EqualTo("hq"));
        }

        [TestCase(" Y ", true, "Accepted.")]
        [TestCase("n", false, "Declined.")]
        [TestCase("대답 Y", true, "Accepted.")]
        [TestCase("answer n", false, "Declined.")]
        public void PendingQuestionsAndTheirChosenRepliesResumeFromSaves(string command, bool accepted, string reply)
        {
            TerminalConversationDefinition definition = QuestionDefinition();
            KernelRuntime r = World(definition);
            Listen(r);
            KernelRuntime waiting = World(definition, false);
            waiting.Restore(r.Capture());
            Assert.That(waiting.TerminalAwaitingAnswer, Is.True);
            Assert.That(waiting.TerminalConversationTranscript(), Is.EqualTo(r.TerminalConversationTranscript()));
            Assert.That(waiting.Execute(command).Success, Is.True);
            Assert.That(waiting.TerminalAwaitingAnswer, Is.False);
            Assert.That(waiting.TerminalLineInProgress, Is.True);

            waiting.AdvanceTerminalConversation(0.5);
            KernelRuntime responding = World(definition, false);
            responding.Restore(waiting.Capture());
            Assert.That(responding.TerminalConversationTranscript(), Is.EqualTo(waiting.TerminalConversationTranscript()));
            Assert.That(responding.Execute("answer n").Success, Is.False);
            Listen(responding);
            Assert.That(responding.TerminalConversationTranscript(), Does.Contain(reply));
            Assert.That(responding.GetTrigger("oath.yes"), Is.EqualTo(accepted));
            Assert.That(responding.GetTrigger("oath.no"), Is.EqualTo(!accepted));
            Assert.That(responding.GetTrigger("tutorial.complete"), Is.True);
            Assert.That(responding.Execute("answer y").Success, Is.False);
        }
        [Test] public void ReadingMailAndReturningToKernelStartsTheConversationOnce()
        {
            KernelRuntime r = World(start: false); r.EnterTerminalPage("kernel"); Assert.That(r.TerminalConversationActive, Is.False);
            r.ReadMail("intro"); r.EnterTerminalPage("mail"); Assert.That(r.TerminalConversationActive, Is.False);
            r.EnterTerminalPage("kernel"); Assert.That(r.TerminalLineInProgress, Is.True);
            Listen(r); Assert.That(r.Execute("help").Success, Is.True); Listen(r);
            Assert.That(r.TerminalConversationActive, Is.False); Assert.That(r.GetTrigger("tutorial.complete"), Is.True);
            string log = r.TerminalConversationTranscript(); r.EnterTerminalPage("kernel"); Assert.That(r.TerminalConversationTranscript(), Is.EqualTo(log));
        }
        [Test] public void TypingRevealsWholeTextElementsWhileCommandsRemainAvailable()
        {
            var definition = Definition(); definition.steps[0].lines = new[] { Line("가😀a\u0301", 1) };
            KernelRuntime r = World(definition); r.AdvanceTerminalConversation(1);
            Assert.That(r.TerminalConversationTranscript(), Does.Contain("가▌").And.Not.Contain("😀"));
            Assert.That(r.TerminalInputLocked, Is.False);
            Assert.That(r.Execute("note = 1").Success, Is.True); Assert.That(r.Data.ContainsKey("note"), Is.True);
            r.AdvanceTerminalConversation(1); Assert.That(r.TerminalConversationTranscript(), Does.Contain("가😀▌"));
            r.AdvanceTerminalConversation(1); Assert.That(r.TerminalLineInProgress, Is.False); Assert.That(r.TerminalConversationTranscript(), Does.Contain("가😀a\u0301"));
        }
        [Test] public void HiddenPagesAndPausedTicksDoNotConsumeMessages()
        {
            var definition = Definition(); definition.steps[0].lines = new[] { Line("A long message", 1) };
            KernelRuntime r = World(definition); r.AdvanceTerminalConversation(2); string before = r.TerminalConversationTranscript();
            r.AdvanceTerminalConversation(100, false); r.AdvanceTerminalConversation(0);
            Assert.That(r.TerminalConversationTranscript(), Is.EqualTo(before)); Assert.That(r.TerminalLineInProgress, Is.True);
        }
        [Test] public void OnlySuccessfulOffScriptActionsCountAndFirstTwoAreForgiven()
        {
            KernelRuntime r = World(); Listen(r);
            Assert.That(r.Execute("side = 1").Success, Is.True); Assert.That(r.Data.ContainsKey("side"), Is.True);
            Assert.That(r.TerminalConversationTranscript(), Does.Contain("수신중..")); Assert.That(r.TerminalDisturbance, Is.Zero);
            Listen(r); Assert.That(r.TerminalConversationTranscript(), Does.Contain("Forgiven once"));
            r.Execute("free side"); Assert.That(r.TerminalDisturbance, Is.Zero); Listen(r);
            Assert.That(r.TerminalConversationTranscript(), Does.Contain("Forgiven twice"));
            r.Execute("other = 1"); Assert.That(r.TerminalDisturbance, Is.Zero);
            Assert.That(r.ConversationProgress("tutorial").deviations, Is.EqualTo(3));
            r.AdvanceTerminalConversation(0.45); Assert.That(r.TerminalDisturbance, Is.EqualTo(1));
            r.AdvanceTerminalConversation(0.6); Assert.That(r.TerminalDisturbance, Is.Zero); Assert.That(r.TerminalLineInProgress, Is.True);
            Listen(r); Assert.That(r.TerminalConversationTranscript(), Does.Contain("Kernel. Follow"));
            Assert.That(r.ConversationProgress("tutorial").stepId, Is.EqualTo("first"));
        }
        [Test] public void ErrorsAndHelpRequestsDoNotAngerTheOperator()
        {
            KernelRuntime r = World(Definition(TerminalGoalKind.Invoke)); Listen(r);
            Assert.That(r.Execute("nonsense.notHere()").Success, Is.False);
            Assert.That(r.Execute("hq.checkComms(1)").Success, Is.False);
            Assert.That(r.Execute("help").Success, Is.True);
            Assert.That(r.ConversationProgress("tutorial").deviations, Is.Zero); Assert.That(r.TerminalLineInProgress, Is.False);
        }
        [Test] public void EquivalentAliasesAndReferenceReceiversSatisfyTheActualActionGoal()
        {
            KernelRuntime r = World(Definition(TerminalGoalKind.Invoke)); Listen(r);
            Assert.That(r.Execute("지휘소.통신확인();").Success, Is.True); Listen(r); Assert.That(r.GetTrigger("tutorial.complete"), Is.True);
            KernelRuntime second = World(Definition(TerminalGoalKind.Invoke), false); second.Store("receiver", second.Reference(second.Entity("hq")));
            second.ReadMail("intro"); second.EnterTerminalPage("kernel"); Listen(second);
            Assert.That(second.Execute("receiver.checkComms()").Success, Is.True); Listen(second); Assert.That(second.GetTrigger("tutorial.complete"), Is.True);
        }
        [Test] public void TutorialSlotNamesNeverOverwriteExistingPlayerDataOrProtocols()
        {
            var definition = Definition(TerminalGoalKind.BindReference); KernelRuntime r = World(definition, false);
            r.Store("practice", Datum.Number(9)); r.SaveProtocol("protocol practice2() { return 1; }");
            r.ReadMail("intro"); r.EnterTerminalPage("kernel"); Listen(r);
            Assert.That(r.ConversationProgress("tutorial").slotName, Is.EqualTo("practice3"));
            Assert.That(r.Execute("practice3 = hq").Success, Is.True); Listen(r);
            Assert.That(r.Data["practice"].value.number, Is.EqualTo(9)); Assert.That(r.GetTrigger("tutorial.complete"), Is.True);
        }
        [Test] public void ReferenceAndReleaseGoalsDoNotCreateOrDestroyWorldObjects()
        {
            var d = Definition(TerminalGoalKind.BindReference); d.steps[1].goal = new TerminalCommandGoal { kind = TerminalGoalKind.Free };
            KernelRuntime r = World(d); Listen(r); int count = r.World.Objects.Count;
            Assert.That(r.Execute("practice = 지휘소;").Success, Is.True); Listen(r);
            Assert.That(r.TerminalExpectedCommand, Is.EqualTo("free practice"));
            Assert.That(r.Execute("삭제 practice").Success, Is.True);
            Assert.That(r.GetTrigger("tutorial.complete"), Is.True); Assert.That(r.World.Objects.Count, Is.EqualTo(count)); Assert.That(r.Entity("hq"), Is.Not.Null);
        }
        [Test] public void EarlyValidWorkIsRecognizedWhenItsLessonIsReached()
        {
            var d = Definition(); d.steps[1].goal = new TerminalCommandGoal { kind = TerminalGoalKind.BindReference, targetId = "hq" };
            KernelRuntime r = World(d); Listen(r); r.Execute("practice = hq"); Listen(r); r.Execute("help"); Listen(r);
            Assert.That(r.GetTrigger("tutorial.complete"), Is.True); Assert.That(r.Data.ContainsKey("practice"), Is.True);
        }
        [Test] public void WorldClockFreezesUntilTheConversationCompletes()
        {
            KernelRuntime r = World(); r.Tick(30); Assert.That(r.Minute, Is.EqualTo(540));
            Listen(r); r.Tick(30); Assert.That(r.Minute, Is.EqualTo(540));
            r.Execute("help"); Listen(r); r.Tick(1); Assert.That(r.Minute, Is.EqualTo(541));
        }
        [Test] public void GuidedStartupWaitsForKernelWithoutLettingTheFirstAppointmentClockAdvance()
        {
            var d = Definition(); d.replacesStartupGuide = true; KernelRuntime r = World(d, false);
            r.ReadMail("intro"); Assert.That(r.TerminalConversationActive, Is.False); Assert.That(r.TerminalConversationPausesWorld, Is.True);
            r.Tick(15); Assert.That(r.Minute, Is.EqualTo(540));
            r.EnterTerminalPage("kernel"); Listen(r); r.Execute("help"); Listen(r); r.Tick(1); Assert.That(r.Minute, Is.EqualTo(541));
        }
        [Test] public void SavingMidLinePreservesTextPositionDeviationCountAndPendingReply()
        {
            KernelRuntime r = World(); Listen(r); r.Execute("a = 1"); Listen(r); r.Execute("free a"); Listen(r); r.Execute("a = 1"); r.AdvanceTerminalConversation(0.2);
            string before = r.TerminalConversationTranscript(); KernelSnapshot saved = r.Capture();
            KernelRuntime restored = World(start: false); restored.Restore(saved);
            Assert.That(restored.TerminalConversationTranscript(), Is.EqualTo(before)); Assert.That(restored.TerminalLineInProgress, Is.True);
            Assert.That(restored.ConversationProgress("tutorial").deviations, Is.EqualTo(3));
            Assert.That(restored.TerminalDisturbance, Is.EqualTo(r.TerminalDisturbance).Within(0.00001));
            Listen(restored); restored.Execute("help"); Listen(restored); Assert.That(restored.GetTrigger("tutorial.complete"), Is.True);
        }
        [Test] public void SnapshotDialogueBuffersAreIndependentCopies()
        {
            KernelRuntime r = World(); KernelSnapshot snapshot = r.Capture(); snapshot.terminalConversations[0].pending[0].text = "changed";
            snapshot.terminalConversations[0].log[0].text = "changed"; Listen(r);
            Assert.That(r.TerminalConversationTranscript(), Does.Contain("Welcome").And.Not.Contain("changed"));
        }
        [Test] public void ExistingSavesThatAlreadyReadTheMailDoNotReceiveANewForcedTutorial()
        {
            KernelRuntime r = World(start: false); r.ReadMail("intro"); KernelSnapshot old = r.Capture(); old.terminalConversations = null;
            KernelRuntime loaded = World(start: false); loaded.Restore(old); loaded.EnterTerminalPage("kernel");
            Assert.That(loaded.TerminalConversationActive, Is.False); Assert.That(loaded.TerminalInputLocked, Is.False);
        }
        [Test] public void NewSavesFromBeforeTheFirstMailRemainEligibleAfterLoading()
        {
            KernelRuntime r = World(start: false); KernelSnapshot saved = r.Capture();
            KernelRuntime loaded = World(start: false); loaded.Restore(saved); loaded.ReadMail("intro"); loaded.EnterTerminalPage("kernel");
            Assert.That(loaded.TerminalLineInProgress, Is.True);
        }
        [Test] public void StoryTriggeredGoalsUseTheSameQuestAndTriggerState()
        {
            var d = Definition(TerminalGoalKind.StoryCondition); d.steps[0].goal.condition.triggersOn = new[] { "ready" };
            KernelRuntime r = World(d); Listen(r); Assert.That(r.TerminalConversationActive, Is.True);
            r.SetTrigger("ready", true); r.AdvanceTerminalConversation(100);
            Assert.That(r.GetTrigger("tutorial.complete"), Is.True);
        }
        [Test] public void LongSessionsKeepABoundedJournalWithoutLosingTheActiveLine()
        {
            KernelRuntime r = World(); Listen(r);
            for (int i = 0; i < 150; i++) { Assert.That(r.Execute("1").Success, Is.True); Listen(r); }
            Assert.That(r.ConversationProgress("tutorial").log.Count, Is.LessThanOrEqualTo(128));
            Assert.That(r.ConversationProgress("tutorial").deviations, Is.EqualTo(150));
            r.Execute("help"); Listen(r); Assert.That(r.GetTrigger("tutorial.complete"), Is.True);
        }
        [Test] public void TranslatingDialogueDoesNotTranslateThePlayersReferenceName()
        {
            var d = Definition(); d.steps[0].lines[0].textKey = "welcome";
            KernelRuntime r = World(d, false); r.Language = CommandLocale.Korean; r.DisplayLanguage = "en";
            r.Texts.Install(new[] { new TextTranslation { key = "welcome", language = "en", text = "Use {command} with {slot}." } });
            r.ReadMail("intro"); r.EnterTerminalPage("kernel"); Listen(r);
            Assert.That(r.TerminalConversationTranscript(), Does.Contain("Use 도움말 with practice."));
            Assert.That(r.Data, Is.Empty);
        }
        [Test] public void InvalidDefinitionsAndDuplicateIdsAreRejected()
        {
            var bad = Definition(); bad.steps[0].lines[0].charactersPerSecond = 0;
            Assert.That(() => World(bad), Throws.TypeOf<CommandException>());
            bad = Definition(); bad.steps[1].id = bad.steps[0].id; Assert.That(() => World(bad), Throws.TypeOf<CommandException>());
            KernelRuntime r = World(); Assert.That(() => r.RegisterTerminalConversation(Definition()), Throws.TypeOf<CommandException>());
        }
        private static TerminalConversationDefinition BranchingCall(TerminalResumePolicy resume = TerminalResumePolicy.ContinueLine)
        {
            return new TerminalConversationDefinition
            {
                id = "branchCall", connectionMode = TerminalConnectionMode.Outgoing, entryStepId = "ask", resumePolicy = resume,
                steps = new[]
                {
                    new TerminalConversationStep { id = "ask", lines = new[] { Line("Choose a path.") }, answers = new[]
                    {
                        new TerminalAnswer { key = "y", nextStepId = "yes" },
                        new TerminalAnswer { key = "n", nextStepId = "no" },
                        new TerminalAnswer { key = "stop", endConversation = true }
                    }, onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "asked", value = true } } } },
                    new TerminalConversationStep { id = "yes", lines = new[] { Line("YES path", 8) }, nextStepId = "end",
                        onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "yes.path", value = true } } } },
                    new TerminalConversationStep { id = "no", lines = new[] { Line("NO path", 8) }, nextStepId = "end",
                        onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "no.path", value = true } } } },
                    new TerminalConversationStep { id = "end", lines = new[] { Line("All done.") } }
                },
                onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "branch.complete", value = true } } }
            };
        }

        [TestCase("y", "yes.path", "no.path")]
        [TestCase("n", "no.path", "yes.path")]
        public void ExplicitAnswerRouteRunsOnlyItsBranchAndThenCompletes(string answer, string expected, string excluded)
        {
            var r = new KernelRuntime();
            r.RegisterTerminalConversation(BranchingCall());
            Assert.That(r.TryPlaceTerminalCall("branchCall"), Is.True);
            Listen(r);
            Assert.That(r.TerminalAwaitingAnswer, Is.True);
            Assert.That(r.Execute(answer).Success, Is.True);
            Listen(r);
            Assert.That(r.TerminalConversationCompleted, Is.True);
            Assert.That(r.GetTrigger(expected), Is.True);
            Assert.That(r.GetTrigger(excluded), Is.False);
            Assert.That(r.GetTrigger("branch.complete"), Is.True);
            Assert.That(r.ConversationProgress("branchCall").completedStepIds, Is.EqualTo(new[] { "ask", answer == "y" ? "yes" : "no", "end" }));
        }

        [TestCase(TerminalResumePolicy.ContinueLine)]
        [TestCase(TerminalResumePolicy.RestartStep)]
        public void SuspendedBranchResumesTheSavedStepWithoutReplayingCompletedSteps(TerminalResumePolicy policy)
        {
            var r = new KernelRuntime();
            TerminalConversationDefinition definition = BranchingCall(policy);
            r.RegisterTerminalConversation(definition);
            r.TryPlaceTerminalCall(definition.id); Listen(r);
            r.Execute("n");
            r.AdvanceTerminalConversation(0.85);
            TerminalConversationProgress progress = r.ConversationProgress(definition.id);
            int revealed = progress.log[progress.activeLog].visibleElements;
            Assert.That(revealed, Is.GreaterThan(0));
            Assert.That(r.DisconnectTerminalConversation(definition.id), Is.True);
            var restored = new KernelRuntime();
            restored.RegisterTerminalConversation(definition);
            restored.Restore(r.Capture());
            Assert.That(restored.TerminalReconnectId, Is.EqualTo(definition.id));
            Assert.That(restored.ResumeTerminalConnection(definition.id), Is.True);
            TerminalConversationProgress resumed = restored.ConversationProgress(definition.id);
            Assert.That(resumed.stepId, Is.EqualTo("no"));
            Assert.That(resumed.completedStepIds, Is.EqualTo(new[] { "ask" }));
            Assert.That(resumed.log[resumed.activeLog].visibleElements,
                Is.EqualTo(policy == TerminalResumePolicy.ContinueLine ? revealed : 0));
            Listen(restored);
            Assert.That(restored.GetTrigger("no.path"), Is.True);
            Assert.That(restored.GetTrigger("yes.path"), Is.False);
            Assert.That(restored.TerminalConversationCompleted, Is.True);
        }

        [Test]
        public void ACallCanDisallowDisconnectOrEndWithoutCompletingItsNormalEffects()
        {
            var r = new KernelRuntime();
            TerminalConversationDefinition locked = BranchingCall();
            locked.disconnectPolicy = TerminalDisconnectPolicy.Locked;
            r.RegisterTerminalConversation(locked);
            r.TryPlaceTerminalCall(locked.id);
            Assert.That(r.TerminalCanDisconnect, Is.False);
            Assert.That(r.DisconnectTerminalConversation(locked.id), Is.False);
            Listen(r); r.Execute("stop");
            Assert.That(r.TerminalConversationCompleted, Is.True);

            TerminalConversationDefinition cancelled = BranchingCall();
            cancelled.id = "cancelled";
            cancelled.disconnectPolicy = TerminalDisconnectPolicy.Abandon;
            cancelled.onComplete = new StoryEffects { triggers = new[] { new TriggerValue { id = "normal.end", value = true } } };
            cancelled.onCancel = new StoryEffects { triggers = new[] { new TriggerValue { id = "cancelled.flag", value = true } } };
            r.RegisterTerminalConversation(cancelled);
            r.TryPlaceTerminalCall(cancelled.id);
            Assert.That(r.DisconnectTerminalConversation(cancelled.id), Is.True);
            Assert.That(r.ConversationProgress(cancelled.id).phase, Is.EqualTo(TerminalConversationPhase.Cancelled));
            Assert.That(r.TerminalConversationEnded, Is.True);
            Assert.That(r.TerminalConversationCompleted, Is.False);
            Assert.That(r.GetTrigger("normal.end"), Is.False);
            Assert.That(r.GetTrigger("cancelled.flag"), Is.True);
            Assert.That(r.TerminalReconnectIds, Is.Empty);
            Assert.That(r.TryPlaceTerminalCall(cancelled.id), Is.False);
        }

        [Test]
        public void BrokenAndCyclicConversationRoutesAreRejected()
        {
            TerminalConversationDefinition definition = BranchingCall();
            definition.steps[1].nextStepId = "missing";
            Assert.That(() => definition.Validate(), Throws.TypeOf<CommandException>());
            definition.steps[1].nextStepId = "ask";
            Assert.That(() => definition.Validate(), Throws.TypeOf<CommandException>());
        }

        private static Entity UnknownPerson(KernelRuntime r, string id)
        {
            Entity person = r.CreateInstance("Person", id, "Hidden name", false);
            person.SetValue("description", Datum.Text("Secret details"));
            r.Register(person, false);
            return person;
        }

        [Test]
        public void ReadingAnObjectBlockMakesOnlyItsIdentityAvailableAndLaterDiscoveryUpgradesIt()
        {
            var r = new KernelRuntime();
            UnknownPerson(r, "unknown");
            r.RegisterMail(new StoryMail { id = "hint", subject = "Message", body = "[[unknown|A witness]]" });
            Assert.That(r.IsDiscovered("unknown"), Is.False);
            r.ReadMail("hint");
            Assert.That(r.IsIdentityOnly("unknown"), Is.True);
            Assert.That(r.CanLinkObject("unknown"), Is.True);
            Assert.That(r.LastKnownValue("unknown", "description").kind, Is.EqualTo(DataKind.Empty));
            Assert.That(r.LastKnownValue("unknown", "name").text, Is.EqualTo("A witness"));
            Assert.That(r.Evidence.Any(item => item.Id == "unknown"), Is.False);
            Assert.That(r.ExecuteLinkedInput("witness = " + CommandObjectReference.Write("unknown"), "witness = A witness").Success, Is.True);
            Assert.That(r.Data["witness"].value.id, Is.EqualTo("unknown"));
            Assert.That(r.Format(r.Data["witness"].value), Is.EqualTo("A witness"));
            r.Discover("unknown", "verified report", observeFields: true);
            Assert.That(r.IsIdentityOnly("unknown"), Is.False);
            Assert.That(r.LastKnownValue("unknown", "description").text, Is.EqualTo("Secret details"));
            Assert.That(r.Evidence.Any(item => item.Id == "unknown"), Is.True);
        }

        [Test]
        public void SpeechDoesNotDiscoverAnObjectUntilItsWholeReferenceHasBeenReceived()
        {
            var r = new KernelRuntime(); UnknownPerson(r, "unknown");
            r.RegisterTerminalConversation(new TerminalConversationDefinition
            {
                id = "hintTalk", advanceWithEnter = true,
                steps = new[] { new TerminalConversationStep { id = "line", lines = new[] { Line("Before [[unknown|Witness]] after", 5) } } }
            });
            r.StartTerminalConversation("hintTalk");
            r.AdvanceTerminalConversation(1.8);
            Assert.That(r.IsDiscovered("unknown"), Is.False);
            r.AdvanceTerminalConversation(2);
            Assert.That(r.IsIdentityOnly("unknown"), Is.True);
            Assert.That(r.LastKnownValue("unknown", "description").kind, Is.EqualTo(DataKind.Empty));
            Assert.That(r.TerminalConversationContent().Spans.Any(span => span.Id == "unknown"), Is.True);
        }

        [Test]
        public void OnlyAuthoredResponseTextCanDeliverNewIdentityHints()
        {
            var r = new KernelRuntime(); UnknownPerson(r, "hidden");
            Entity desk = r.CreateInstance("Place", "desk", "Desk", false); r.Register(desk, true);
            desk.Operations.Add(new OperationDefinition { Code = "report", ReturnKind = DataKind.Text, Result = Datum.Text("[[hidden|Witness]]") }.Compile());
            var literal = r.Execute("copy = \"[[hidden|Forged]]\"");
            Assert.That(literal.Success, Is.True);
            Assert.That(r.IsDiscovered("hidden"), Is.False);
            ExecutionResult result = r.Execute("desk.report()");
            Assert.That(result.Success, Is.True);
            Assert.That(r.IsIdentityOnly("hidden"), Is.True);
            Assert.That(result.LinkedContent.Spans.Single().Id, Is.EqualTo("hidden"));
            Assert.That(result.Message, Is.EqualTo("Witness"));
            desk.Operations.Add(new OperationDefinition
            {
                Code = "accept", Parameters = new[] { new OperationInput { Name = "person", Kind = DataKind.Person } },
                ReturnKind = DataKind.Text, Result = Datum.Text("accepted")
            }.Compile());
            Assert.That(r.ExecuteLinkedInput("witness = " + CommandObjectReference.Write("hidden"), "witness = Witness").Success, Is.True);
            Assert.That(r.Execute("desk.accept(witness)").Success, Is.True);
        }

        [Test]
        public void DispatchedReportHintsArriveWithTheThreadAndSurviveAnInFlightSave()
        {
            KernelRuntime Create()
            {
                KernelRuntime r = ClinicScenario.Create(); UnknownPerson(r, "hintPerson");
                Entity desk = r.CreateInstance("Place", "hintDesk", "Desk", false); r.Register(desk, true);
                desk.Operations.Add(new OperationDefinition
                {
                    Code = "report", ReturnKind = DataKind.Text, Result = Datum.Text("[[hintPerson|Witness]]"),
                    DispatchToThread = true, Minutes = 2
                }.Compile());
                return r;
            }
            KernelRuntime runtime = Create();
            Assert.That(runtime.Execute("hintDesk.report()").Value.kind, Is.EqualTo(DataKind.Task));
            Assert.That(runtime.IsDiscovered("hintPerson"), Is.False);
            KernelRuntime restored = Create();
            restored.Restore(runtime.Capture());
            restored.Tick(5);
            Assert.That(restored.IsIdentityOnly("hintPerson"), Is.True);
            Assert.That(restored.LastKnownValue("hintPerson", "description").kind, Is.EqualTo(DataKind.Empty));
        }

        private static TerminalConversationDefinition ConsoleCall(string id, string contact, string speaker, string line, double speed = 32) =>
            new TerminalConversationDefinition
            {
                id = id, contactId = contact, speaker = speaker, connectionMode = TerminalConnectionMode.Outgoing,
                steps = new[] { new TerminalConversationStep { id = "listen", lines = new[] { Line(line, speed) },
                    goal = new TerminalCommandGoal { kind = TerminalGoalKind.Help } } }
            };

        [Test]
        public void MainAndEachContactHaveIndependentSavedConsolePagesWithSharedConnectionNotices()
        {
            KernelRuntime World()
            {
                var r = ClinicScenario.Create(); r.DisplayLanguage = "en";
                r.RegisterTerminalConversation(ConsoleCall("alice-first", "alice", "Alice", "First Alice message [[hq|Office]]."));
                r.RegisterTerminalConversation(ConsoleCall("bob-first", "bob", "Bob", "Private Bob message."));
                r.RegisterTerminalConversation(ConsoleCall("alice-second", "alice", "Alice", "Second Alice message."));
                return r;
            }
            var runtime = World();
            Assert.That(runtime.Execute("personalNote = 1").Success, Is.True);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.Contain("> personalNote = 1"));
            Assert.That(runtime.TryPlaceTerminalCall("alice-first"), Is.True); runtime.AdvanceTerminalConversation(1000);
            string firstPage = runtime.TerminalConsolePageKey;
            Assert.That(firstPage, Is.Not.EqualTo(KernelRuntime.GeneralConsolePage));
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.Contain("→ Connection started (Alice)").And.Contain("First Alice message").And.Not.Contain("personalNote"));
            Assert.That(runtime.TerminalConsoleTranscript().Content.Spans.Single().Id, Is.EqualTo("hq"));
            Assert.That(runtime.Execute("aliceNote = 11").Success, Is.True);
            Assert.That(runtime.DisconnectTerminalConversation("alice-first"), Is.True);
            Assert.That(runtime.TerminalConsolePageKey, Is.EqualTo(KernelRuntime.GeneralConsolePage));
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.Contain("→ Connection started (Alice)").And.Contain("← Connection ended (Alice)")
                .And.Contain("personalNote").And.Not.Contain("First Alice message").And.Not.Contain("aliceNote"));

            Assert.That(runtime.TryPlaceTerminalCall("bob-first"), Is.True); runtime.AdvanceTerminalConversation(1000);
            Assert.That(runtime.TerminalConsolePageKey, Is.Not.EqualTo(firstPage));
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.Contain("Private Bob message").And.Not.Contain("Alice").And.Not.Contain("personalNote"));
            Assert.That(runtime.DisconnectTerminalConversation("bob-first"), Is.True);

            Assert.That(runtime.ResumeTerminalConnection("alice-first"), Is.True);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.Contain("First Alice message").And.Contain("aliceNote").And.Contain("← Connection ended (Alice)").And.Not.Contain("Private Bob message"));
            Assert.That(runtime.Execute("help").Success, Is.True);
            Assert.That(runtime.TerminalConsolePageKey, Is.EqualTo(KernelRuntime.GeneralConsolePage));
            Assert.That(runtime.TryPlaceTerminalCall("alice-second"), Is.True); runtime.AdvanceTerminalConversation(1000);
            Assert.That(runtime.TerminalConsolePageKey, Is.EqualTo(firstPage));
            string savedPage = runtime.TerminalConsoleTranscript().Text;
            Assert.That(savedPage, Does.Contain("First Alice message").And.Contain("Second Alice message").And.Not.Contain("Private Bob message"));
            Assert.That(savedPage.IndexOf("First Alice message", StringComparison.Ordinal), Is.LessThan(savedPage.IndexOf("Second Alice message", StringComparison.Ordinal)));
            var restored = World(); restored.Restore(runtime.Capture());
            Assert.That(restored.TerminalConsoleTranscript().Text, Is.EqualTo(savedPage));
            Assert.That(restored.Data["aliceNote"].value.number, Is.EqualTo(11));
            Assert.That(restored.DisconnectTerminalConversation("alice-second"), Is.True);
            Assert.That(restored.TerminalConsoleTranscript().Text, Does.Contain("personalNote").And.Contain("← Connection ended (Bob)").And.Not.Contain("Second Alice message"));
        }

        [Test]
        public void ClearingTheCurrentPagePreservesObjectsConversationProgressAndOtherPages()
        {
            var definition = ConsoleCall("clear-call", "alice", "Alice", "ABCDEFGH", 1);
            KernelRuntime World() { var r = ClinicScenario.Create(); r.RegisterTerminalConversation(definition); return r; }
            var runtime = World();
            Assert.That(runtime.Execute("note = 42").Success, Is.True);
            Assert.That(runtime.Execute("화면.클리어()").Success, Is.True);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Is.Empty);
            Assert.That(runtime.Data["note"].value.number, Is.EqualTo(42));
            runtime.Execute("retained = 7");
            Assert.That(runtime.TryPlaceTerminalCall(definition.id), Is.True);
            runtime.AdvanceTerminalConversation(3.1);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.EndWith("ABC"));
            Assert.That(runtime.TerminalConsoleTranscript().CursorIndex, Is.EqualTo(runtime.TerminalConsoleTranscript().Text.Length));
            string step = runtime.ConversationProgress(definition.id).stepId;
            Assert.That(runtime.Execute("screen.clear()").Success, Is.True);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Is.Empty);
            runtime.AdvanceTerminalConversation(1000);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Is.EqualTo("DEFGH"));
            Assert.That(runtime.TerminalConsoleTranscript().CursorIndex, Is.EqualTo(-1));
            Assert.That(runtime.ConversationProgress(definition.id).stepId, Is.EqualTo(step));
            Assert.That(runtime.DisconnectTerminalConversation(definition.id), Is.True);
            Assert.That(runtime.TerminalConsoleTranscript().Text, Does.Contain("retained = 7").And.Not.Contain("note = 42"));
            var restored = World(); restored.Restore(runtime.Capture());
            Assert.That(restored.ResumeTerminalConnection(definition.id), Is.True);
            Assert.That(restored.TerminalConsoleTranscript().Text, Does.Contain("DEFGH").And.Not.Contain("ABC").And.Not.Contain("retained"));
            Assert.That(restored.Execute("help").Success, Is.True);
            Assert.That(restored.TerminalConversationCompleted, Is.True);
        }

        [Test]
        public void LibraryEditsCannotSkipThePracticeStepAndDeletingCountsAsFreeWhenUnlocked()
        {
            var tutorial = Definition(TerminalGoalKind.BindReference);
            tutorial.unlockCommandsByStep = true;
            tutorial.steps[1].goal = new TerminalCommandGoal { kind = TerminalGoalKind.Free };
            var game = World(tutorial);
            Listen(game);
            string name = game.ConversationProgress(tutorial.id).slotName;
            game.Store(name, game.Reference(game.Entity("hq")));
            int id = game.Data[name].id;
            Assert.Throws<CommandException>(() => game.RenameLibraryVariable(id, "otherName"));
            Assert.Throws<CommandException>(() => game.DeleteLibraryVariable(id));
            Assert.That(game.Execute(name + " = hq").Success, Is.True);
            Listen(game);
            Assert.That(game.TerminalExpectedGoal, Is.EqualTo(TerminalGoalKind.Free));
            game.DeleteLibraryVariable(id);
            Assert.That(game.TerminalConversationCompleted, Is.True);
        }

        [Test]
        public void ScreenCommandsAreAlwaysAvailableAndDoNotCountAsTutorialDetours()
        {
            TerminalConversationDefinition tutorial = Definition();
            tutorial.unlockCommandsByStep = true; tutorial.replacesStartupGuide = true;
            var runtime = World(tutorial);
            runtime.Language = CommandLocale.Korean;
            double minute = runtime.Minute;
            Assert.That(runtime.Complete("화면.", linkObjects: true).Select(c => c.Replacement), Is.EqualTo(new[]
                { "화면.클리어()", "화면.글자크기(", "화면.글자색상(", "화면.배경색상(" }));
            Assert.That(runtime.Complete("화면.글자색상(초", linkObjects: true).Single().Replacement, Is.EqualTo("화면.글자색상(초록)"));
            Assert.That(runtime.Execute("화면.글자크기(32)").Success, Is.True);
            Assert.That(runtime.Execute("화면.글자색상(녹색)").Success, Is.True);
            Assert.That(runtime.Execute("screen.backgroundColor(\"#123456\")").Success, Is.True);
            Assert.That(runtime.Execute("screen.fontSize(5)").Success, Is.False);
            Assert.That(runtime.Execute("screen.fontSize(40)").Success, Is.False);
            Assert.That(runtime.Execute("screen.fontSize(26.5)").Success, Is.False);
            Assert.That(runtime.Execute("screen.textColor(unknown)").Success, Is.False);
            Assert.That(runtime.ConsoleSettings.fontSize, Is.EqualTo(32));
            Assert.That(runtime.ConsoleSettings.textColor, Is.EqualTo("#99E6B3"));
            Assert.That(runtime.ConsoleSettings.backgroundColor, Is.EqualTo("#123456"));
            Assert.That(runtime.Minute, Is.EqualTo(minute));
            Assert.That(runtime.ConversationProgress(tutorial.id).deviations, Is.Zero);
            var restored = World(tutorial, false); restored.Restore(runtime.Capture());
            Assert.That(restored.ConsoleSettings.fontSize, Is.EqualTo(32));
            Assert.That(restored.ConsoleSettings.textColor, Is.EqualTo("#99E6B3"));
            Assert.That(restored.Execute("screen.textColor(default)").Success, Is.True);
            Assert.That(restored.ConsoleSettings.textColor, Is.Empty);
            Assert.That(restored.Execute("화면.배경색상(기본)").Success, Is.True);
            Assert.That(restored.ConsoleSettings.backgroundColor, Is.Empty);
        }

        [Test]
        public void ConsoleCursorIsMetadataAndDoesNotChangeTheLastLineWhenItFinishes()
        {
            var runtime = new KernelRuntime();
            var definition = ConsoleCall("cursor", "alice", "Alice", "ABC", 1);
            runtime.RegisterTerminalConversation(definition);
            runtime.TryPlaceTerminalCall(definition.id);
            runtime.AdvanceTerminalConversation(2.1);
            TerminalTranscript typing = runtime.TerminalConsoleTranscript();
            Assert.That(typing.Text, Does.EndWith("AB").And.Not.Contain("▌"));
            Assert.That(typing.CursorIndex, Is.EqualTo(typing.Text.Length));
            Assert.That(typing.Slice(typing.Text.Length - 2, 2).CursorIndex, Is.EqualTo(2));
            runtime.AdvanceTerminalConversation(0.95);
            TerminalTranscript complete = runtime.TerminalConsoleTranscript();
            Assert.That(complete.Text, Does.EndWith("ABC").And.Not.Contain("▌"));
            Assert.That(complete.CursorIndex, Is.EqualTo(-1));
        }

        [Test]
        public void LegacyDialogueSavesAcquireIndependentConsolePagesWithoutLosingTheirHistory()
        {
            var definition = ConsoleCall("old-call", "alice", "Alice", "Previously received testimony.");
            KernelRuntime World() { var r = ClinicScenario.Create(); r.RegisterTerminalConversation(definition); return r; }
            var runtime = World(); runtime.TryPlaceTerminalCall(definition.id); runtime.AdvanceTerminalConversation(1000);
            runtime.DisconnectTerminalConversation(definition.id);
            KernelSnapshot old = runtime.Capture(); old.terminalConsole = null;
            foreach (var log in old.terminalConversations.Single().log) log.consoleOrder = 0;
            var restored = World(); restored.Restore(old);
            Assert.That(restored.TerminalConsoleTranscript().Text, Does.Contain("→ 연결 시작 (Alice)").And.Contain("← 연결 종료 (Alice)")
                .And.Not.Contain("Previously received testimony."));
            Assert.That(restored.ResumeTerminalConnection(definition.id), Is.True);
            Assert.That(restored.TerminalConsoleTranscript().Text, Does.Contain("Previously received testimony.").And.Contain("← 연결 종료 (Alice)"));
            Assert.That(restored.ConsoleSettings.fontSize, Is.EqualTo(TerminalConsoleSettings.DefaultFontSize));
        }
    }
}
