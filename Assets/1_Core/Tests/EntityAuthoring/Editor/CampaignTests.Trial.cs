using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;

namespace Codetective.Tests.Operations
{
    public sealed partial class CampaignTests
    {
        private static KernelScenarioDefinition Trial =>
            AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/TrialScenario.asset");

        [Test]
        public void TrialRoutesOlderSlotsToTheirOriginalScenario()
        {
            var fresh = Trial;
            var old = fresh.ForSave(null);
            Assert.That(old, Is.Not.SameAs(fresh));
            var previous = old.CreateRuntime();
            Assert.That(previous.Entity("Maggie"), Is.Not.Null);
            var legacy = previous.Capture();
            legacy.campaignId = null;
            fresh.ForSave(legacy.campaignId).CreateRuntime().Restore(legacy);

            var trial = fresh.CreateRuntime();
            Assert.That(trial.Entity("Maggie"), Is.Null);
            Assert.That(fresh.ForSave(trial.Capture().campaignId), Is.SameAs(fresh));
            Assert.Throws<CommandException>(() => trial.Restore(legacy));
            Assert.Throws<CommandException>(() => previous.Restore(trial.Capture()));
            Assert.Throws<CommandException>(() => fresh.ForSave("unavailable"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TrialFromFreshSlotToFinalSubmission(bool variant)
        {
            alternate = variant;
            scenario = Trial;
            game = scenario.CreateRuntime();
            EntityAssetTests.FinishTutorialAndReceiveFirstMission(game, signOath: !variant);
            const string mail = "government-first-mission";
            Assert.That(game.ReadMail(mail).body, Does.Contain("[[Ada|"));
            Assert.That(game.ReportForMail(mail), Is.Null);
            Assert.That(game.GetCaseReport("c02"), Is.Null);
            game.AcceptMail(mail);
            game.EnterTerminalPage("kernel");
            game.CompleteTerminalIntroduction("case01-briefing");
            TerminalOnboardingTests.ReadBriefing(game);
            Mount("A01");
            Assert.That(game.IsDiscovered("sourceReel"), Is.False);
            Assert.That(game.GetCaseReport("c01").pageNumber, Is.EqualTo(1));
            Act("Ada", "대화하기");
            Act("Ada", "질문하기", "Erin");
            Act("Ada", "질문하기", "OnAir");
            Submit("c01", "Erin", "stub", "radio");
            Act("radio", "진입하기");
            Act("Ned", "대화하기");
            Act("reel", "읽기");
            Analyze("spool", "airFile", null, "sourceReel", 2, resume: true);
            Act("photo", "살펴보기");
            Assert.That(game.InspectPhoto(0.32f, 0.64f).Success, Is.True);
            Assert.That(game.IsDiscovered("crate"), Is.False);
            game.ActivePhoto.Flip();
            Assert.That(game.InspectPhoto(0.68f, 0.64f).Success, Is.True);
            Reject("c01", 1, "airtime", "reel", "crate");
            Submit("c01", variant ? "reel" : "airtime", "sourceReel", "crate");
            Act("ramp", "진입하기");
            Act("booth", "진입하기");
            Act("Erin", "대화하기");
            Submit("c01", "account", "witness");
            Act("ramp", "살펴보기");
            Assert.That(game.ExecuteLinkedInput("공구 = 조합(" + CommandObjectReference.Write("flatBit") + ", " + CommandObjectReference.Write("driverGrip") + ")", "공구 = 조합(심, 자루)").Success, Is.True);
            WaitForFieldReport();
            Act("punchClock", "분해하기", "flatDriver");
            Inspect("punchClock", EvidenceSide.Front, 330, 268, "jammedTape");
            Act("entrySlip", "대조하기", "tally");
            Inspect("route", EvidenceSide.Back, 202, 210, "fold");
            Act("Ada", "제시하기", "receipt");
            Act("Glen", "제시하기", "namesMatch");
            Submit("c01", "namesMatch", "receipt", "statement", "bill");
            Visit("nightwork");

            Reload();
            Accept("c02");
            Mount("A02");
            Act("Cora", "질문하기", "Sam");
            Act("Cora", "질문하기", "Strike");
            Submit("c02", "tickets", "cardS", "register");
            Act("wash", "진입하기");
            Act("press", "살펴보기");
            Act("cycle", "대조하기", "knot");
            Act("callS", "읽기");
            Analyze("duet", "inside", "outside", "sync", 4, resume: true);
            if (variant) Act("Ruth", "제시하기", "sync");
            else
            {
                Assert.That(game.IsInClinic("nightPass"), Is.True);
                game.HandItemToThread("nightPass", game.Threads.First(t => t.State == AgentState.Ready).Id);
                WaitForFieldReport();
                Act("nightPass", "사용하기", "wash");
                Assert.That(game.Execute(CommandObjectReference.Write("hq") + ".물건요청(" + CommandObjectReference.Write("nightPass") + ")").Success, Is.True);
                game.Tick(0.1);
                Reload();
                game.Tick(2);
                AwaitWalkIn("passReturn");
                game.AdvanceVisitPresentation(game.CurrentAppointment.id, VisitPhase.Arriving);
                game.ReplyToConsultationChoice(0, "nightPass");
                CompleteVisit();
                Assert.That(game.GetTrigger("june.returned"), Is.True);
            }
            Reject("c02", 1, "pair", "callS", "roster");
            Submit("c02", "pair", "sync", "roster");
            Act("Cora", "제시하기", "roster");
            Act("Hugh", "제시하기", "tickets");
            Act("billS", "대조하기", "envelope");
            Act("Hugh", "제시하기", "nightOrder");
            Submit("c02", "nightOrder", "bond", "payment");

            Reload();
            AwaitWalkIn("theatreSteps");
            CompleteVisit(recordKeywords: variant);
            Assert.That(game.IsDiscovered("pier"), Is.EqualTo(variant));
            Reload();
            if (variant) Act("pier", "살펴보기");
            else Visit("maeWait");
            Accept("c03");
            Mount("A03");
            Act("Iris", "질문하기", "rescueCall");
            Act("Iris", "질문하기", "Wade");
            Reject("c03", 0, "rescueCall", "headCount", "riverNote");
            Submit("c03", "message", "headCount", variant ? "pierLog" : "riverNote");
            Act("barge", "진입하기");
            MarkSound("barge", "후진합니다");
            Act("barge", "살펴보기");
            Act("lift", "확보하기");
            Act("Ellen", "제시하기", "headCount");
            Submit("c03", "spot", "useList", "savedVan");
            Analyze("touch", "grease", "glove", "print", 5, resume: true);
            Act("Sid", "제시하기", "print");
            Act("Ellen", "제시하기", "message");
            Submit("c03", "print", "override", "rehab");

            Assert.That(game.GetCaseReport("supplement"), Is.Null);
            Reload();
            Visit("returnRequest");
            game.ReadMail(CodeCaseCompiler.MailId("supplement"));
            Act("Ellen", "제시하기", "stamp");
            Inspect("red", EvidenceSide.Back, 202, 210, "fold");
            Act("slip", "읽기");
            Act("slip", "대조하기", "lease");
            Reject("supplement", 0, "slip", variant ? "red" : "narrow");
            Submit("supplement", "days", variant ? "red" : "narrow");

            Reload();
            if (!variant) Visit("returnVisit");
            Accept("c04");
            Mount("A04");
            Act("Miles", "질문하기", "glow");
            Act("library", "살펴보기");
            Act("annex", "진입하기");
            Act("lens", "대조하기", "planB");
            Reject("c04", 1, "count", "lens");
            Submit("c04", "count", "yard");
            Act("station", "진입하기");
            if (!variant) Act("station", "이송하기");
            Analyze("reed", "orderBus", null, "under", 9, resume: true);
            if (variant) Act("station", "이송하기");
            Submit("c04", "stop", variant ? "lateBus" : "earlyBus", "under");
            Act("Joy", "제시하기", "under");
            Act("faxLog", "대조하기", "under");
            Act("Kit", "제시하기", "routing");
            Submit("c04", "transfer", "routing", "cash", variant ? "lateBus" : "earlyBus");

            Reload();
            Visit(variant ? "lateFamily" : "earlyFamily");
            Visit("lastCaller");
            Accept("c05");
            Mount("A05");
            Act("Kit", "대화하기");
            Act("tagA", "대조하기", "cash");
            Submit("c05", "pickup", "dockMatch");
            Act("quay", "진입하기");
            Act("Liv", "제시하기", "boxes");
            Act("authorization", "대조하기", "nightOrder");
            Act("authorization", "대조하기", "headCount");
            Submit("c05", "hired", "returnList");
            Act("boothB", "진입하기");
            Act("hub", "진입하기");
            Analyze("duet", "origin", "feed", "same", 4, resume: true);
            MarkSound("hub", "기침");
            Act("hub", "살펴보기");
            Act("hub", variant ? "확보하기" : "이송하기");
            Submit("c05", "same", "bellLog", variant ? "sealed" : "pass");
            Act("gallery", "진입하기");
            Analyze("reed", "work", null, "version", 8, resume: true);
            Act("Dale", "제시하기", "version");
            Act("cabinet", "진입하기");
            Reject("c05", 1, "pact", "work", "logged", "aim");
            Submit("c05", "pact", "version", "logged", "aim");
            Act("gallery", "중단하기");
            Act("Bell", "체포하기");
            Act("cabinet", variant ? "중단하기" : "확보하기");
            Act("guarded", "읽기");
            Submit("c05", "stopped", "guarded", variant ? "erased" : "originals", variant ? "total" : "open");
            Reload();
            Assert.That(game.GetTrigger("case.c05.resolved"), Is.True);
            Assert.That(game.GetTrigger(variant ? "end.washed" : "end.center"), Is.True);
            Assert.That(game.Inbox(Mailbox.Kernel).Select(m => m.id), Does.Contain(variant ? "dispatch-05B" : "dispatch-05A"));
            Visit(variant ? "shortShift" : "newShift");
            if (variant) return;
            Assert.That(game.ProfileReportMail("kernel"), Is.EqualTo("case.personal.mail"));
            game.ReadMail("case.personal.mail");
            Act("bagK", "읽기");
            Inspect("bagK", EvidenceSide.Back, 202, 210, "fold");
            Submit("personal", "replyK", "carbonK");
            Act("carbonK", "대조하기", "pact");
            Reject("personal", 0, "replyK");
            Submit("personal", "entryK");
            Assert.That(game.GetTrigger("kernel.known"), Is.True);
        }
    }
}
