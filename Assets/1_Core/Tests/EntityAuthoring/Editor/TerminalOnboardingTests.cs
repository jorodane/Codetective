using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests.Operations
{
    public sealed class TerminalOnboardingTests
    {
        private TerminalConversationAsset asset;
        [SetUp] public void Setup() => asset = TerminalOnboarding.Create();
        [TearDown] public void Cleanup()
        { foreach (ContentTextTableAsset table in asset.textTables) UnityEngine.Object.DestroyImmediate(table); UnityEngine.Object.DestroyImmediate(asset); }
        internal static void ReadBriefing(KernelRuntime runtime)
        {
            while (runtime.TerminalLineInProgress)
            {
                runtime.AdvanceTerminalConversation(1000);
                if (runtime.TerminalLineInProgress) Assert.That(runtime.ContinueTerminalLine(), Is.True);
            }
        }
        private KernelRuntime World(CommandLocale commands = CommandLocale.Korean, string display = "ko")
        {
            KernelRuntime r = ClinicScenario.Create(); r.Language = commands; r.DisplayLanguage = display; ContentTextTableAsset.Install(r, asset.textTables);
            r.RegisterMail(new StoryMail { id = "government-intro", mailbox = Mailbox.Kernel, requiresAcceptance = true }); r.RegisterTerminalConversation(asset.conversation);
            r.ReadMail("government-intro"); r.AcceptMail("government-intro");
            r.EnterTerminalPage("kernel"); Assert.That(r.AcceptTerminalConnection("kernel-onboarding"), Is.True); return r;
        }
        private static void SignAndReadInstructions(KernelRuntime runtime)
        {
            ReadBriefing(runtime);
            Assert.That(runtime.TerminalInputPromptStepId, Is.EqualTo("oath"));
            Assert.That(runtime.Execute("y").Success, Is.True);
            ReadBriefing(runtime);
            Assert.That(runtime.TerminalInputPromptStepId, Is.EqualTo("help"));
        }
        [TestCase(CommandLocale.Korean, "ko", "y")]
        [TestCase(CommandLocale.English, "en", "y")]
        [TestCase(CommandLocale.English, "ko", "n")]
        public void AuthoredTutorialTeachesCommandsAndRecordsTheOathWithoutAdvancingTheWorkday(CommandLocale commands, string display, string answer)
        {
            KernelRuntime r = World(commands, display); int sent = 0; int entities = r.World.Objects.Count;
            string[] expected = commands == CommandLocale.Korean
                ? new[] { "도움말", "연습 = 지휘소", "연습.통신확인()", "삭제 연습" }
                : new[] { "help", "practice = hq", "practice.checkComms()", "free practice" };
            while (r.TerminalConversationActive && sent < 10)
            {
                ReadBriefing(r);
                if (!r.TerminalConversationActive) break;
                if (r.TerminalAwaitingAnswer)
                {
                    Assert.That(sent, Is.Zero);
                    Assert.That(r.TerminalQuestion, Does.Contain(display == "en" ? "sign" : "서명"));
                    Assert.That(r.TerminalConversationForConsole().CommandExamples, Is.Empty);
                    Assert.That(r.TerminalConversationTranscript(), Does.Contain(display == "en" ? "Answer> [y][n]" : "대답> [y][n]"));
                    Assert.That(r.TerminalAnswerUsage, Is.EqualTo("y / n"));
                    Assert.That(r.Execute(answer).Success, Is.True);
                    continue;
                }
                string command = r.TerminalExpectedCommand;
                Assert.That(sent, Is.LessThan(expected.Length));
                Assert.That(command, Is.EqualTo(expected[sent]));
                TerminalTranscript console = r.TerminalConversationForConsole();
                var example = console.CommandExamples.Last();
                string framed = r.TerminalExpectedGoal == TerminalGoalKind.BindReference ? command.Substring(0, command.IndexOf('=') + 1) : command;
                Assert.That(console.Text.Substring(example.Start, example.Length), Is.EqualTo(framed));
                if (r.TerminalExpectedGoal == TerminalGoalKind.BindReference)
                {
                    ObjectReferenceText message = r.TerminalConversationContent();
                    ObjectReferenceSpan target = message.Spans.Single();
                    Assert.That(target.Id, Is.EqualTo("hq"));
                    string prefix = command.Substring(0, command.IndexOf('=') + 2);
                    Assert.That(message.Text, Does.Contain(prefix.TrimEnd()));
                    Assert.That(r.ExecuteLinkedInput(prefix + CommandObjectReference.Write(target.Id),
                        prefix + message.Text.Substring(target.Start, target.Length)).Success, Is.True);
                }
                else
                {
                    Assert.That(r.TerminalConversationTranscript(), Does.Contain(command));
                    Assert.That(r.Execute(command).Success, Is.True, command);
                }
                sent++;
            }
            ReadBriefing(r);
            Assert.That(sent, Is.EqualTo(4)); Assert.That(r.TerminalConversationActive, Is.False);
            Assert.That(r.GetTrigger("terminal.onboarding.complete"), Is.True); Assert.That(r.Data.ContainsKey(r.ConversationProgress("kernel-onboarding").slotName), Is.False);
            Assert.That(r.GetTrigger("kernel.oath.accepted"), Is.EqualTo(answer == "y"));
            Assert.That(r.GetTrigger("kernel.oath.declined"), Is.EqualTo(answer == "n"));
            Assert.That(r.World.Objects.Count, Is.EqualTo(entities)); Assert.That(r.Minute, Is.EqualTo(540));
            Assert.That(r.TerminalConversationTranscript(), display == "en" ? Does.Contain("You found Kernel.") : Does.Contain("Kernel을 찾으셨군요."));
            Assert.That(r.TerminalEndedConnectionId, Is.EqualTo("kernel-onboarding"));
            Assert.That(r.TerminalConsoleTranscript().Text, display == "en"
                ? Does.Contain("Good luck.").And.EndWith("← Connection ended (Field Support)")
                : Does.Contain("그럼 행운을 빕니다.").And.EndWith("← 연결 종료 (현장지원과)"));
        }

        [Test]
        public void LoadingThePreviousEndOfLessonOathDoesNotRepeatCompletedCommands()
        {
            KernelRuntime r = World();
            ReadBriefing(r);
            KernelSnapshot snapshot = r.Capture();
            var progress = snapshot.terminalConversations.Single(item => item.id == "kernel-onboarding");
            progress.completedStepIds.AddRange(new[] { "help", "reference", "invoke", "release" });

            KernelRuntime loaded = World();
            loaded.Restore(snapshot);
            Assert.That(loaded.TerminalAwaitingAnswer, Is.True);
            Assert.That(loaded.Execute("y").Success, Is.True);
            ReadBriefing(loaded);
            Assert.That(loaded.TerminalEndedConnectionId, Is.EqualTo("kernel-onboarding"));
            Assert.That(loaded.GetTrigger("kernel.oath.accepted"), Is.True);
        }

        [Test]
        public void AnOldSaveAtTheDeclarationLessonResumesWithTheLinkedAssignment()
        {
            KernelRuntime r = World(CommandLocale.English, "en");
            SignAndReadInstructions(r);
            Assert.That(r.Execute("help").Success, Is.True);
            ReadBriefing(r);
            KernelSnapshot snapshot = r.Capture();
            snapshot.terminalConversations[0].stepId = "allocate";

            KernelRuntime restored = World(CommandLocale.English, "en");
            restored.Restore(snapshot);
            ReadBriefing(restored);
            Assert.That(restored.TerminalExpectedCommand, Is.EqualTo("practice = hq"));
            Assert.That(restored.TerminalConversationTranscript(), Does.Contain("Type practice =, then click headquarters"));
            Assert.That(restored.TerminalConversationContent().Spans.Last().Id, Is.EqualTo("hq"));
            Assert.That(restored.CanUseTerminalKeyword("code"), Is.False);
            Assert.That(restored.CanUseTerminalKeyword("free"), Is.False);
            Assert.That(restored.Execute("hq.checkComms()").Success, Is.False);
            Assert.That(restored.Execute("practice = hq").Success, Is.True);
            Assert.That(restored.ConversationProgress("kernel-onboarding").stepId, Is.EqualTo("invoke"));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void TypingTheDisplayedHeadquartersAndSendingTheCommsCommandDuringTheInstructionsNeedsNoExtraEnter(int acknowledgedLines)
        {
            KernelRuntime runtime = World(); SignAndReadInstructions(runtime);
            Assert.That(runtime.Execute("도움말").Success, Is.True); ReadBriefing(runtime);
            DisplayedObjectReference[] displayed = DisplayedObjectReference.FromText(runtime.TerminalConversationContent());
            Assert.That(runtime.Complete("연습 = 지", linkObjects: true, displayedReferences: displayed).Single().Replacement,
                Is.EqualTo("연습 = " + CommandObjectReference.Write("hq")));
            Assert.That(runtime.ExecuteLinkedInput("연습 = 지휘소", "연습 = 지휘소", displayed).Success, Is.True);
            Assert.That(runtime.ConversationProgress("kernel-onboarding").stepId, Is.EqualTo("invoke"));

            // Send the correct command either at the dot help or the final
            // example. Neither should keep a second Enter gate after success.
            for (int i = 0; i < acknowledgedLines; i++)
            {
                runtime.AdvanceTerminalConversation(1000); Assert.That(runtime.ContinueTerminalLine(), Is.True);
            }
            Assert.That(runtime.TerminalLineInProgress, Is.True);
            ExecutionResult result = runtime.ExecuteLinkedInput("연습.통신확인()", "연습.통신확인()", displayed);
            Assert.That(result.Success, Is.True);
            Assert.That(result.Message, Does.Contain("Ready"));
            runtime.AdvanceTerminalConversation(1000);
            Assert.That(runtime.ConversationProgress("kernel-onboarding").stepId, Is.EqualTo("release"));
            Assert.That(runtime.TerminalExpectedGoal, Is.EqualTo(TerminalGoalKind.Free));
            Assert.That(runtime.TerminalExpectedCommand, Is.EqualTo("삭제 연습"));
            Assert.That(runtime.ContinueTerminalLine(), Is.False);
        }
        [Test] public void ThirdSuccessfulDetourUsesTheAuthoredAngryReplyAndRecoversToTheSameLesson()
        {
            KernelRuntime r = World(); SignAndReadInstructions(r);
            Assert.That(r.Execute("도움말").Success, Is.True);
            ReadBriefing(r);
            foreach (string name in new[] { "첫번째", "두번째", "세번째" })
            {
                Assert.That(r.ExecuteLinkedInput(name + " = " + CommandObjectReference.Write("hq"), name + " = 지휘소").Success, Is.True);
                if (name != "세번째") ReadBriefing(r);
            }
            r.AdvanceTerminalConversation(0.5);
            Assert.That(r.TerminalDisturbance, Is.GreaterThan(0));
            ReadBriefing(r); Assert.That(r.TerminalConversationTranscript(), Does.Contain("지금은 장난칠 때가 아닙니다."));
            Assert.That(r.ConversationProgress("kernel-onboarding").stepId, Is.EqualTo("reference"));
            Assert.That(r.ExecuteLinkedInput("연습 = " + CommandObjectReference.Write("hq"), "연습 = 지휘소").Success, Is.True);
            Assert.That(r.ConversationProgress("kernel-onboarding").stepId, Is.EqualTo("invoke"));
        }
        [Test] public void ConversationUsesTheScenarioRegistryAndCanBeSavedWithLocalizedPendingLines()
        {
            var scenario = ScriptableObject.CreateInstance<KernelScenarioDefinition>(); var mail = ScriptableObject.CreateInstance<StoryMailAsset>();
            try
            {
                mail.message.id = "government-intro"; mail.message.mailbox = Mailbox.Kernel; mail.message.requiresAcceptance = true;
                scenario.mail = new[] { mail }; scenario.terminalConversations = new[] { asset }; KernelRuntime r = scenario.CreateRuntime();
                r.ReadMail("government-intro"); r.AcceptMail("government-intro");
                r.EnterTerminalPage("kernel"); Assert.That(r.AcceptTerminalConnection("kernel-onboarding"), Is.True); r.AdvanceTerminalConversation(0.5);
                KernelRuntime restored = scenario.CreateRuntime(); restored.Restore(r.Capture());
                Assert.That(restored.TerminalConversationTranscript(), Is.EqualTo(r.TerminalConversationTranscript()));
                restored.DisplayLanguage = "en"; restored.AdvanceTerminalConversation(1000);
                Assert.That(restored.TerminalConversationTranscript(), Does.Contain("You found Kernel."));
            }
            finally { UnityEngine.Object.DestroyImmediate(scenario); UnityEngine.Object.DestroyImmediate(mail); }
        }
    }
}
