using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Codetective.Tests.Operations
{
    public sealed class CampaignTests
    {
        private KernelScenarioDefinition scenario;
        private KernelRuntime game;
        private bool alternate, highRisk, explore;

        private void Start()
        {
            scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            game = scenario.CreateRuntime();
            EntityAssetTests.FinishTutorialAndReceiveFirstMission(game);
            const string mail = "government-first-mission";
            game.ReadMail(mail);
            Assert.That(game.ReportForMail(mail), Is.Null);
            game.AcceptMail(mail);
            game.EnterTerminalPage("kernel");
            game.CompleteTerminalIntroduction("case01-briefing");
            TerminalOnboardingTests.ReadBriefing(game);
        }

        private void Reload()
        {
            var save = JsonUtility.ToJson(game.Capture());
            game = scenario.CreateRuntime();
            game.Restore(JsonUtility.FromJson<KernelSnapshot>(save));
        }

        private void Act(string target, string action, string argument = null)
        {
            void Bind(string alias, string id)
            {
                Assert.That(game.IsDiscovered(id), Is.True, "Unseen reference " + id);
                string command = alias + " = " + CommandObjectReference.Write(id);
                ExecutionResult result = game.ExecuteLinkedInput(command, alias + " = " + id);
                Assert.That(result.Success, Is.True, command + " / " + result.Message);
            }
            Bind("대상", target);
            if (argument != null) Bind("자료", argument);
            string source = "대상." + action + "(" + (argument == null ? "" : "자료") + ")";
            ExecutionResult answer = game.ExecuteLinkedInput(source, source);
            Assert.That(answer.Success, Is.True, target + "." + action + "(" + argument + ") / " + answer.Message);
            for (int n = 0; n < 5 && game.Threads.Any(t => t.State == AgentState.Executing); n++)
            {
                if (game.CurrentAppointment != null) CompleteVisit();
                game.Tick(1.1);
            }
            if (game.CurrentAppointment != null) CompleteVisit();
            Assert.That(game.Threads.Any(t => t.State == AgentState.Waiting), Is.False, game.Threads.FirstOrDefault(t => t.State == AgentState.Waiting)?.Message);
        }

        private void Submit(string code, params string[] answers)
        {
            CaseReportView page = game.GetCaseReport(code);
            Assert.That(page, Is.Not.Null, code);
            CaseReportSlotView[] slots = page.questions.SelectMany(q => q.slots).ToArray();
            Assert.That(slots.Length, Is.EqualTo(answers.Length), page.pageTitle);
            for (int i = 0; i < answers.Length; ++i)
                Assert.That(game.SetCaseReportAnswer(code, page.pageId, slots[i].id, answers[i]), Is.True, answers[i]);
            var result = game.SubmitCaseReportPage(code, page.pageId);
            Assert.That(result.accepted, Is.True, page.pageTitle + " / " + string.Join(", ", result.rejectedSlots));
            Assert.That(page.IsFinal, Is.EqualTo(result.completed && code != "personal"), page.pageTitle);
            Assert.That(page.additional, Is.EqualTo(code == "supplement"), page.pageTitle);
        }

        private void First()
        {
            Start();
            CaseReportView page = game.GetCaseReport("c01");
            Assert.That(game.SetCaseReportAnswer("c01", page.pageId, page.questions[0].slots[0].id, "VictorHale"), Is.True);
            Assert.That(game.SubmitCaseReportPage("c01", page.pageId).feedback, Does.Contain("소속"));
            Assert.That(game.Execute("화면.수사기록()").Message, Does.Not.Contain("05"));
            if (explore) Act("Maggie", "대화하기");
            Act("Maggie", "질문하기", "VictorHale");
            Assert.That(game.TerminalConsoleTranscript().Content.Spans.Select(s => s.Id), Does.Contain("terms"));
            Act("Maggie", "질문하기", "GlobalMindFair");
            Act("invite", "읽기");
            Submit("c01", "VictorHale", "terms", "terms");
            Act("hall", "진입하기");
            Act("Chloe", "질문하기", "VictorHale");
            Act("Chloe", "제시하기", "OfficialAttendance");
            Act("Evelyn", "제시하기", "OfficialAttendance");
            if (alternate)
            {
                Act("hall", "살펴보기");
                Act("photo", "읽기");
            }
            else
            {
                Act("Rachel", "질문하기", "VictorHale");
                Act("Rachel", "제시하기", "badge");
            }
            Submit("c01", alternate ? "terms" : "badge", "OfficialAttendance", alternate ? "rules" : "wardNote");
            Act("demo", "살펴보기");
            Act("h17", "읽기");
            Assert.That(game.IsDiscovered("rescue"), Is.False);
            Act("annex", "진입하기");
            Submit("c01", alternate ? "photo" : "route", "rescue");
            Act("Maggie", "제시하기", "rescue");
            if (explore) Act("Maggie", "대화하기");
            Act("VictorHale", "대화하기");
            Act("Daniel", "제시하기", "rescue");
            if (alternate) Act("Reed", "질문하기", "Daniel");
            else Act("Daniel", "질문하기", "VictorHale");
            Act("Reed", "제시하기", "wire");
            if (explore) Act("VictorHale", "제시하기", "bank");
            Submit("c01", alternate ? "danielWord" : "victorWord", "bank", alternate ? "reedMemo" : "sale");
        }

        private void Visit(string id, bool slow = false)
        {
            game.Tick(.05);
            if (game.CurrentAppointment == null && game.NextAppointment?.startMinute - game.Minute < 8)
            {
                game.WaitForNextAppointment();
                CompleteVisit();
            }
            Assert.That(game.CurrentAppointment?.id, Is.EqualTo("walkin:" + id), game.ClockText);
            CompleteVisit(slow);
        }

        private void CompleteVisit(bool slow = false)
        {
            var visit = game.CurrentAppointment;
            game.AdvanceVisitPresentation(visit.id, VisitPhase.Arriving);
            if (slow) game.Tick(26);
            for (int n = 0; n < 16 && game.CurrentConsultation != null; n++)
            {
                if (game.CurrentConsultation.ResponseCount > 0) game.ReplyToConsultationChoice(alternate ? 1 : 0);
                else game.Reply();
            }
            Assert.That(game.CurrentAppointment.phase, Is.EqualTo(VisitPhase.Closing));
            if (game.SecurityIntervention) Assert.That(game.Inbox(Mailbox.Kernel).Any(m => m.id == "case.c05.mail"), Is.False);
            game.AdvanceVisitPresentation(visit.id, VisitPhase.Closing);
            game.AdvanceVisitPresentation(visit.id, VisitPhase.Departing);
        }

        private void Accept(string id)
        {
            string mail = CodeCaseCompiler.MailId(id);
            Assert.That(game.Inbox(Mailbox.Kernel).Any(m => m.id == mail), Is.True, id);
            game.ReadMail(mail);
            Assert.That(game.ReportForMail(mail), Is.Null);
            game.ChooseMail(mail, "connect");
            game.EnterTerminalPage("kernel");
            Assert.That(game.TerminalIntroductionTitle, Does.StartWith("Case."));
            game.CompleteTerminalIntroduction(game.TerminalConversationId);
            TerminalOnboardingTests.ReadBriefing(game);
            Assert.That(game.TerminalConversationActive, Is.False);
        }

        private void Second()
        {
            Visit("nightwork");
            Accept("c02");
            Act("June", "대화하기");
            Act("Lyle", "대화하기");
            if (explore)
            {
                Act("cassette", "읽기");
                Act("June", "제시하기", "cassette");
                Act("Lyle", "제시하기", "receipt");
                Act("roster", "읽기");
            }
            Submit("c02", alternate ? "roster" : "job", "cassette");
            Act("center", "진입하기");
            Act("Iris", "제시하기", alternate ? "roster" : "booking");
            if (explore)
            {
                Act("Iris", "제시하기", "booking");
                Act("cassette", "대조하기", "tape");
                Act("minutes", "대조하기", "cassette");
            }
            if (alternate) Act("cassette", "대조하기", "minutes");
            else Act("tape", "대조하기", "cassette");
            Submit("c02", alternate ? "minutes" : "tape", "splice");
            Act("center", "살펴보기");
            Act("Finn", "제시하기", "order");
            Act("Lyle", "제시하기", "order");
            Act("Finn", "제시하기", "voucher");
            Act("center", "확보하기");
            Act("June", "제시하기", "splice");
            Act("June", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain("탈수기가 멎으니까"));
            Act("Owen", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain("제분소 앞"));
            Submit("c02", "order", "voucher", "commission");
        }

        private void Third()
        {
            Visit("theatreSteps");
            Accept("c03");
            Act("Owen", "대화하기");
            Act("Owen", "제시하기", "flood");
            Submit("c03", "confession", "step");
            Act("theatre", "살펴보기");
            Act("theatre", "진입하기");
            Act("bag", "대조하기", "ledger");
            if (explore) Act("ledger", "대조하기", "bag");
            Act("Owen", "제시하기", "bag");
            if (alternate) Act("Owen", "제시하기", "plan");
            else Act("clinic", "진입하기");
            Act("Owen", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain(alternate ? "초를 끄고도" : "왼손으로 썼네요"));
            if (explore)
            {
                Act("clinic", "진입하기");
                Act("Owen", "제시하기", "chart");
                Act("Mira", "제시하기", "note");
                Act("therapy", "읽기");
            }
            Submit("c03", "match", alternate ? "film" : "chart");
            Act("Nora", "제시하기", "note");
            Act("Ben", "대화하기");
            const string noticeId = "case.supplement.mail";
            const string nextCase = "case.c04.mail";
            string CaseEntry() => game.Execute("화면.수사기록()").Message.Split('\n').Single(line => line.StartsWith("CASE 03"));
            bool Delivered(string id) => game.Inbox(Mailbox.Kernel).Any(mail => mail.id == id);

            Assert.That(game.GetCaseReport("c03").IsFinal, Is.True);
            Submit("c03", alternate ? "attest" : "note", "note");
            var original = game.ReviewedAnswers("c03").Select(row => row.Answer).ToArray();
            Assert.That(original, Has.Length.EqualTo(6));
            Reload();
            Assert.That(game.GetCaseReport("c03").completed, Is.True);
            Assert.That(CaseEntry(), Does.EndWith("종결"));
            Assert.That(Delivered(noticeId), Is.False);
            Assert.That(Delivered(nextCase), Is.False);
            Assert.That(game.GetCaseReport("supplement"), Is.Null);
            Visit("returnRequest");
            Assert.That(Delivered(noticeId), Is.True);
            Assert.That(game.ReportForMail(noticeId), Is.Null);
            Assert.That(CaseEntry(), Does.EndWith("종결"));
            StoryMail notice = game.ReadMail(noticeId);
            Assert.That(notice.subject, Does.Contain("CASE 03").And.Contain("수사 결과 검토 통보"));
            Assert.That(notice.body, Does.Contain("어떻게든 NSF의 활동을 저지하십시오.").And.Not.Contain("승인합니다"));
            Assert.That(CaseEntry(), Does.Contain("최종 보고서 반려"));
            Assert.That(game.ReportForMail(noticeId).title, Is.EqualTo(game.GetCaseReport("c03").title));
            Assert.That(game.ReportForMail(noticeId).IsFinal, Is.True);
            Assert.That(game.GetCaseReport("c03").completed, Is.True);
            Assert.That(game.SubmitCaseReportPage("c03", "page3").accepted, Is.False);
            Act("Allen", "대화하기");
            Act("outbox", "읽기");
            if (explore) Act("Mira", "제시하기", "register");
            Act("Mira", "제시하기", "outbox");
            Act("Allen", "제시하기", "outbox");
            Act("manifest", "읽기");
            CaseReportView report = game.GetCaseReport("supplement");
            game.SetCaseReportAnswer("supplement", report.pageId, report.questions[0].slots[0].id, "register");
            Assert.That(game.SubmitCaseReportPage("supplement", report.pageId).accepted, Is.False);
            Assert.That(game.GetTrigger("records.full"), Is.False);
            Reload();
            Assert.That(game.ReviewedAnswers("c03").Select(row => row.Answer), Is.EqualTo(original));
            Assert.That(game.ReportForMail(noticeId).questions[0].slots[0].selectedEntityId, Is.EqualTo("register"));
            Assert.That(CaseEntry(), Does.Contain("최종 보고서 반려"));
            Assert.That(Delivered(nextCase), Is.False);
            Submit("supplement", alternate ? "register" : "export", alternate ? "handover" : "fax");
            Assert.That(Delivered(nextCase), Is.True);
            Assert.That(CaseEntry(), Does.EndWith("종결"));
            Assert.That(game.ReviewedAnswers("c03").Select(row => row.Answer), Is.EqualTo(original));
            Assert.That(game.ReviewedAnswers("supplement").Count(), Is.EqualTo(2));
            Assert.That(game.GetTrigger("records.full"), Is.EqualTo(alternate));
            Assert.That(game.ReviewedAnswers("c01").Count(), Is.EqualTo(11));
            Assert.That(game.ReviewedAnswers("c01").First().Details, Does.Contain("Meridian"));
            if (alternate) Assert.That(game.Inbox(Mailbox.Clinic).Any(m => m.id == "dispatch-03"), Is.True);
            else Visit("returnVisit");
        }

        private void Fourth()
        {
            Accept("c04");
            Act("Ray", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain(alternate ? "일곱 분" : "네 분"));
            Act("city", "대조하기", "change");
            if (explore) Act("change", "대조하기", "city");
            Submit("c04", "pair", "change");
            Act("Ray", "제시하기", "change");
            if (explore) Act("copyJ", "읽기");
            if (alternate) Act("Ray", "제시하기", "city");
            else Act("bus", "살펴보기");
            Submit("c04", alternate ? "signed" : "voices", alternate ? "charter" : "copyJ");
            if (!alternate) Act("bus", "이송하기");
            Act("headOffice", "진입하기");
            Act("Holt", "제시하기", "change");
            Act("headOffice", "살펴보기");
            if (alternate) Act("bus", "이송하기");
            if (explore)
            {
                Act("bus", "이송하기");
                Act("Holt", "제시하기", "copyJ");
            }
            Act("Ray", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain("베개에서 빠진 깃털"));
            Assert.That(game.GetTrigger("transfer.late"), Is.EqualTo(alternate));
            Submit("c04", alternate ? "admission" : "approval", "broadcast");
            Act("broadcast", "전송하기");
            Act("Lena", "대화하기");
            Submit("c04", alternate ? "arrival" : "received", "repeal");
            Assert.That(game.Execute("화면.수사기록()").Message, Does.Not.Contain("05"));
            Assert.That(game.Inbox(Mailbox.Kernel).Any(m => m.id == "case.c05.mail"), Is.False);
            Visit(alternate ? "lateFamily" : "earlyFamily", alternate);
            Assert.That(game.CurrentAppointment.id, Is.EqualTo("walkin:lastCaller"));
            Reload();
            Visit("lastCaller");
        }

        private void Fifth()
        {
            game.ReadMail("case.c05.mail");
            Act("notebook", "읽기");
            Act("directory", "읽기");
            Assert.That(game.Execute("화면.수사기록(1)").LinkedContent.Spans.Select(s => s.Id), Does.Contain("h17"));
            Act("manifest", "대조하기", "h17");
            if (explore)
            {
                Act("h17", "대조하기", "manifest");
                Act("notebook", "살펴보기");
                Act("press", "살펴보기");
                Act("store", "살펴보기");
            }
            var page = game.GetCaseReport("c05");
            game.SetCaseReportAnswer("c05", page.pageId, page.questions[2].slots[0].id, "water");
            Assert.That(game.SubmitCaseReportPage("c05", page.pageId).feedback, Does.Contain("치환문"));
            Assert.That(game.Execute("최종위치 = water").Success, Is.True);
            Submit("c05", "west", alternate ? "stop" : "commute", "water");
            Act("water", "진입하기");
            Act("window", "살펴보기");
            Act("window", "진입하기");
            Act("sequence", "읽기");
            if (explore)
            {
                Act("Park", "대화하기");
                Act("vault", "살펴보기");
                game.ReadMail("case.personal.mail");
                Act("archiveK", "대조하기", "caseLog");
                Act("caseLog", "읽기");
                Submit("personal", "self", "prison", "caseLog");
            }
            if (!alternate)
            {
                Act("waiting", "살펴보기");
                Act("waiting", "이송하기");
                Act("imprint", "살펴보기");
                Act("imprint", "확보하기");
                Act("vault", "살펴보기");
                Assert.That(game.ProfileReportMail("kernel"), Is.EqualTo("case.personal.mail"));
                game.ReadMail(game.ProfileReportMail("kernel"));
                Act("caseLog", "대조하기", "archiveK");
                Act("archiveK", "읽기");
                var personal = game.GetCaseReport("personal");
                Assert.That(game.SetCaseReportAnswer("personal", personal.pageId, personal.questions[2].slots[0].id, "appointmentLetter"), Is.True);
                Assert.That(game.SubmitCaseReportPage("personal", personal.pageId).feedback, Does.Contain("부임 장소"));
                Submit("personal", "self", "mission", "caseLog");
            }
            Submit("c05", alternate ? "list" : "wrist", "sequence", alternate ? "seal" : "meeting");
            if (alternate)
            {
                if (explore)
                {
                    Act("hq", "사격요청", "Park");
                    Assert.That(game.GetTrigger("scientist.lost"), Is.True);
                    Assert.That(game.Execute("hq.사격요청(Park)").Success, Is.False);
                }
                if (highRisk)
                {
                    Act("Sage", "체포하기");
                    Assert.That(game.Threads.Count(t => t.State == AgentState.Disconnected), Is.EqualTo(1));
                }
                else Act("hq", "사격요청", "Sage");
                Act("imprint", "중단하기");
                Act("sequence", "전송하기");
            }
            else
            {
                Act("Park", "체포하기");
                Act("Sage", "체포하기");
                Act("vault", "확보하기");
            }
            Act("wash", "중단하기");
            Submit("c05", "lock", alternate ? "idle" : "scientist", alternate ? "microfilm" : "book", "custody");
            Reload();
            Assert.That(game.GetTrigger("end.washed"), Is.EqualTo(alternate));
            Assert.That(game.GetTrigger("end.center"), Is.Not.EqualTo(alternate));
            string ending = game.ReadMail(alternate ? "dispatch-05B" : "dispatch-05A").body;
            Assert.That(ending, Does.Contain(highRisk ? "돌아오지 않았습니다" : alternate ? "의장 사망" : "전원의 인계"));
            Assert.That(game.Execute("Park.체포하기()").Success, Is.False);
            Assert.That(game.Execute("hq.사격요청(Park)").Success, Is.False);
            Visit(alternate ? "shortShift" : "newShift");
        }

        [Test]
        public void AReturnNoticeRequiresTheActualFinalReceiptEvenIfStoryTriggersAreSet()
        {
            Start();
            game.SetTrigger("ward.request", true);
            game.SetTrigger("case.c03.resolved", true);
            Assert.That(game.Inbox(Mailbox.Kernel).Select(m => m.id), Does.Not.Contain("case.supplement.mail"));
            Assert.Throws<CommandException>(() => game.ReadMail("case.supplement.mail"));
            Assert.That(game.GetCaseReport("supplement"), Is.Null);
        }

        [Test]
        public void EachGraphOpensAloneAndHasEvidenceRoutesForAllPages()
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            var catalog = definition.CreateRuntime();
            int pages = 0, slots = 0;
            foreach (CodeCaseDocument original in definition.ReadCaseDocuments())
            {
                string path = original.title;
                CodeCaseDocument document = CodeCaseAsset.Read(JsonUtility.ToJson(original));
                var graph = new CodeCaseCompiler(document);
                Assert.That(graph.Warnings(), Is.Empty, path);
                var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
                Assert.That(plan.ReportWarnings(), Is.Empty, path);
                Assert.That(document.nodes.Where(n => !plan.IsReachable(n)).Select(n => n.id), Is.Empty, path);
                var campaign = new CodeCaseBranchPlan(document, catalog);
                Assert.That(campaign.ReportWarnings(), Is.Empty, path);
                Assert.That(document.nodes.Where(n => !campaign.IsReachable(n)).Select(n => n.id), Is.Empty, path);
                var checkpoints = CodeCaseReportGraph.OrderedNodes(document);
                pages += checkpoints.Length;
                slots += checkpoints.Sum(n => n.reportPage.questions.Sum(q => q.slots.Length));
                var isolated = ClinicScenario.Create();
                CodeCaseCompiler.Install(isolated, new[] { document }, isolatedPreview: true);
                isolated.ReadMail(CodeCaseCompiler.EntryId(document));
            }
            Assert.That(pages, Is.EqualTo(19));
            Assert.That(slots, Is.EqualTo(47));
            var appointments = definition.storyVisits.Single().plan.appointments;
            var draft = CodeCaseConsultationGraph.CreateDraft(appointments, "사건 내방");
            var firstVisit = draft.nodes.Single(n => n.consultationKey == "nightwork" && n.kind == CaseNodeKind.Conversation);
            firstVisit.visitRules.condition.triggersOn[0] = "custom.checkpoint";
            Assert.That(appointments.Single(a => a.id == "nightwork").condition.triggersOn[0], Is.EqualTo("case.c01.resolved"));
            var edited = CodeCaseConsultationGraph.BuildAppointments(draft, appointments);
            Assert.That(edited.Single(a => a.id == "nightwork").condition.triggersOn[0], Is.EqualTo("custom.checkpoint"));
            Assert.That(edited.Single(a => a.id == "lastCaller").securityIntervention, Is.True);
        }

        [Test]
        public void WalkInsCanWaitThroughLunchAndOvernightAndOnlyHappenOnce()
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            game = ClinicScenario.Create();
            foreach (var appointment in definition.storyVisits.Single().plan.appointments.Take(2))
                game.RegisterWalkIn(appointment);
            game.Tick(ClinicHours.LunchStart - game.Minute);
            game.SetTrigger("case.c01.resolved", true);
            game.Tick(10);
            Assert.That(game.CurrentAppointment, Is.Null);
            game.Tick(ClinicHours.LunchEnd - game.Minute);
            Visit("nightwork");
            game.Tick(ClinicHours.Closing - game.Minute - 3);
            game.SetTrigger("case.c02.resolved", true);
            game.Tick(3);
            Assert.That(game.CurrentAppointment, Is.Null);
            game.NextDay();
            Visit("theatreSteps");
            game.Tick(3);
            Assert.That(game.CurrentAppointment, Is.Null);
        }

        [Test]
        public void PrototypeSaveRestoresCaseActionsAndRetainsThePlayersReferences()
        {
            Start();
            Assert.That(game.Execute("신고인 = Maggie").Success, Is.True);
            var snapshot = game.Capture();
            var prototype = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>(
                "Assets/1_Core/Story/InformationSample/Case01InformationSample.asset").CreateRuntime();
            var old = prototype.Capture().entities.Where(e => e.schemaId.StartsWith("Information")).ToArray();
            Assert.That(old.Any(e => e.id == "Maggie"), Is.True);
            snapshot.entities = snapshot.entities.Where(e => !old.Any(previous => previous.id == e.id)).Concat(old).ToArray();
            game = scenario.CreateRuntime();
            game.Restore(snapshot);
            Assert.That(game.Data["신고인"].value.id, Is.EqualTo("Maggie"));
            Act("Maggie", "질문하기", "VictorHale");
            Assert.That(game.IsDiscovered("terms"), Is.True);
            Reload();
            Submit("c01", "VictorHale", "terms", "terms");
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(true, false, true)]
        public void Campaign(bool other, bool risk, bool revisit)
        {
            alternate = other;
            highRisk = risk;
            explore = revisit;
            First();
            Reload();
            Second();
            Third();
            Fourth();
            Fifth();
        }
    }
}
