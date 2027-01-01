using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Codetective.Tests.Operations
{
    public sealed partial class CampaignTests
    {
        private KernelScenarioDefinition scenario;
        private KernelRuntime game;
        private bool alternate, highRisk, explore, readBinding, traceArchives;

        [SetUp]
        public void ResetRoute() => alternate = highRisk = explore = readBinding = traceArchives = false;

        private void Start()
        {
            scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            game = scenario.CreateRuntime();
            EntityAssetTests.FinishTutorialAndReceiveFirstMission(game, signOath: !explore);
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
            WaitForFieldReport();
        }

        private void WaitForFieldReport()
        {
            for (int n = 0; n < 5 && game.Threads.Any(t => t.State == AgentState.Executing); n++)
            {
                if (game.CurrentAppointment != null) CompleteVisit();
                game.Tick(1.1);
            }
            if (game.CurrentAppointment != null) CompleteVisit();
            Assert.That(game.Threads.Any(t => t.State == AgentState.Waiting), Is.False, game.Threads.FirstOrDefault(t => t.State == AgentState.Waiting)?.Message);
        }

        // Fill every slot as a player would. A refusal must identify the unsupported
        // claim even if the other answers are correct and the clue itself is known.
        private void Reject(string code, int disputed, params string[] answers)
        {
            var page = game.GetCaseReport(code);
            var slots = page.questions.SelectMany(q => q.slots).ToArray();
            Assert.That(slots.Length, Is.EqualTo(answers.Length), page.pageId);
            for (int i = 0; i < answers.Length; i++)
                Assert.That(game.SetCaseReportAnswer(code, page.pageId, slots[i].id, answers[i]), Is.True, answers[i]);
            var result = game.SubmitCaseReportPage(code, page.pageId);
            Assert.That(result.accepted, Is.False, page.pageId);
            Assert.That(result.rejectedSlots, Is.EquivalentTo(new[] { slots[disputed].id }), page.pageId);
            Assert.That(result.feedback, Is.Not.Null.And.Not.Empty, answers[disputed]);
            Assert.That(game.IsCaseReportPageSubmitted(code, page.pageId), Is.False);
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

        [TestCase(false)]
        [TestCase(true)]
        public void BothAssemblyOrdersYieldTheRequiredCorridorRecord(bool reverse)
        {
            alternate = reverse;
            First(workshop: true);
        }

        [Test]
        public void InspectingTheBackOfTheLedgerProvidesAnAlternateReportRoute()
        {
            readBinding = true;
            First(workshop: true);
        }

        private void InvestigateGuardRoom()
        {
            DisplayedObjectReference[] Screen() => DisplayedObjectReference.FromText(game.TerminalConsoleTranscript().Content);
            void Send(string source, string result)
            {
                var answer = game.ExecuteLinkedInput(source, source, Screen());
                Assert.That(answer.Success, Is.True, source + " / " + answer.Message);
                Assert.That(game.IsDiscovered(result), Is.False, "Wait for the field report");
                if (result == "flatDriver")
                {
                    Assert.That(game.Data["공구"].value.kind, Is.EqualTo(DataKind.Task));
                    if (alternate) Reload();
                }
                game.Tick(1.1);
                Assert.That(game.IsDiscovered(result), Is.True, result);
            }

            game.Language = CommandLocale.Korean;
            Assert.That(game.Complete("조합").Any(c => c.Replacement == "조합("), Is.False);
            Assert.That(game.Execute("combine(flatBit, driverGrip)").Success, Is.False);
            Act("guardDoor", "살펴보기");
            Assert.That(game.Execute("guardDoor.open(guardDoor)").Success, Is.False);
            Assert.That(game.FieldMap().Any(r => r.Id == "guardPost"), Is.False);
            Assert.That(game.FieldMap().Single(r => r.Id == "annex").Exits.Any(e => e.otherId == ""), Is.True);
            var operative = game.Threads.Single(t => game.ThreadInventory(t.Id).Contains("guardKey"));
            Send("경비실문.열기(경비실열쇠)", "punchClock");
            Assert.That(game.FieldMap().Single(r => r.Id == "guardPost").Last, Is.Null);
            string move = operative.Id + ".이동(" + CommandObjectReference.Write("guardPost") + ")";
            Assert.That(game.ExecuteLinkedInput(move, move).Success, Is.True);
            game.Tick(0.31);
            var workshop = game.FieldMap().Single(r => r.Id == "guardPost");
            Assert.That(workshop.Live, Is.True);
            Assert.That(workshop.Label, Is.EqualTo("경비실"));
            Assert.That(workshop.Last.contacts.Select(c => c.label), Is.EquivalentTo(new[] { "출입기록계", "드라이버심(-)", "드라이버손잡이", "드라이버심(+)" }));
            if (alternate)
            {
                var other = game.Threads.First(t => t != operative && t.State == AgentState.Ready);
                Assert.That(game.Execute(other.Id + ".이동(guardPost)").Success, Is.True);
                game.Tick(3);
                Assert.That(game.Execute(other.Id + ".줍기(driverGrip)").Success, Is.True);
                Assert.That(game.Execute(operative.Id + ".줍기(flatBit)").Success, Is.True);
                game.Tick(0.5);
                Assert.That(game.ThreadInventory(operative.Id), Does.Contain("flatBit"));
                Assert.That(game.ThreadInventory(other.Id), Does.Contain("driverGrip"));
                Assert.That(game.Execute("조합(flatBit, driverGrip)").Success, Is.False);
                Assert.That(game.Execute(other.Id + ".내려놓기(driverGrip)").Success, Is.True);
                game.Tick(0.5);
                Assert.That(game.Execute(operative.Id + ".이동(annex)").Success, Is.True);
                game.Tick(0.3);
                Assert.That(game.Execute(operative.Id + ".내려놓기(flatBit)").Success, Is.True);
                game.Tick(0.5);
                Assert.That(game.Execute("조합(flatBit, driverGrip)").Success, Is.False);
                Assert.That(game.Execute(operative.Id + ".줍기(flatBit)").Success, Is.True);
                game.Tick(0.5);
                Assert.That(game.Execute(operative.Id + ".이동(guardPost)").Success, Is.True);
                game.Tick(0.3);
            }
            Assert.That(game.Complete("조합").Any(c => c.Replacement == "조합("), Is.True);
            Assert.That(game.Complete("공구 = 조").Any(c => c.Replacement == "공구 = 조합("), Is.True);
            Assert.That(game.Execute("combine(flatBit, flatBit)").Success, Is.False);
            Assert.That(game.Execute("combine(flatBit, crossBit)").Success, Is.False);
            Assert.That(game.Execute("combine(flatBit)").Success, Is.False);
            Assert.That(game.Execute("combine(flatBit, driverGrip, crossBit)").Success, Is.False);
            Assert.That(game.ExecuteLinkedInput("조합(드라이버심(-), 드라이버손잡이)", "").Success, Is.False);
            Assert.That(game.Complete("조합(드라이버심(-", linkObjects: true, displayedReferences: Screen())
                .Single().DisplayedReference?.Id, Is.EqualTo("flatBit"));
            var second = game.Complete("조합(드라이버심(-), ", linkObjects: true, displayedReferences: Screen());
            Assert.That(second.Any(c => c.Replacement.EndsWith(CommandObjectReference.Write("driverGrip"))), Is.True);
            Assert.That(second.Any(c => c.Replacement.EndsWith(CommandObjectReference.Write("flatBit"))), Is.False);
            Assert.That(second.Any(c => c.Replacement.EndsWith(CommandObjectReference.Write("crossBit"))), Is.True);
            if (alternate)
            {
                string bind = "자루 = " + CommandObjectReference.Write("driverGrip");
                Assert.That(game.ExecuteLinkedInput(bind, "자루 = 드라이버손잡이").Success, Is.True);
                Send("공구 = combine(자루, " + CommandObjectReference.Write("flatBit") + ")", "flatDriver");
                Assert.That(game.IsDiscovered("crossDriver"), Is.False);
            }
            else
            {
                Send("조합(드라이버손잡이, 드라이버심(+))", "crossDriver");
                Act("punchClock", "조사하기");
                var closed = game.ActiveInspection;
                Assert.That(closed.PartAt(330, 268), Is.EqualTo("cover"));
                Assert.That(game.InspectPart(470, 205).Message, Does.Contain("홈"));
                var wrong = game.InspectionTools();
                Assert.That(wrong.Draft.Text, Does.Contain("나사 머리").And.EndWith(".분해하기("));
                var option = wrong.Complete(wrong.Prefix).Single();
                Assert.That(option.Label, Does.Contain("십자드라이버"));
                Assert.That(option.Replacement, Does.EndWith(CommandObjectReference.Write("crossDriver") + ")"));
                Assert.That(game.UseInspectionTool(wrong, option.Replacement, option.Label).Success, Is.True);
                game.Tick(1.1);
                Assert.That(closed.Feedback, Does.Contain("걸려서"));
                Assert.That(closed.PartAt(470, 205), Is.EqualTo("screw"));
                Assert.That(game.IsDiscovered("punchTape"), Is.False);
                game.CloseInspection();
                Send("공구 = 조합(드라이버심(-), 드라이버손잡이)", "flatDriver");
            }
            Assert.That(game.Data["공구"].value.id, Is.EqualTo("flatDriver"));
            Assert.That(game.Data["공구"].value.schemaId, Is.EqualTo("Tool"));
            Assert.That(game.Execute("공구.조사하기()").Success, Is.True);
            Assert.That(game.ActiveInspection.Show(EvidenceSide.Bottom), Is.True);
            Assert.That(game.InspectPart(360, 225).Message, Does.Contain("납작"));
            Assert.That(game.ActiveInspection.ReferenceId, Is.EqualTo("flatBit"));
            game.ActiveInspection.Show(EvidenceSide.Front);
            game.InspectPart(360, 100);
            Assert.That(game.ActiveInspection.ReferenceId, Is.EqualTo("driverGrip"));
            game.CloseInspection();
            Assert.That(game.ThreadInventory(operative.Id), Does.Contain("flatDriver"));
            Assert.That(game.TerminalConsoleTranscript().Content.Text, Does.Contain("공구 = 일자드라이버"));
            Assert.That(Screen().Any(link => link.Id == "flatDriver"), Is.True);
            Assert.That(game.IsCompletedCommand("combine(driverGrip, flatBit)"), Is.True);
            Assert.That(game.IsCompletedCommand("flatBit.combine(driverGrip)"), Is.True);
            Assert.That(game.Complete("조합(드라이버심(-), 드라이버손", linkObjects: true, displayedReferences: Screen())
                .Any(c => c.PreviouslyCompleted), Is.True);
            Reload();
            Assert.That(game.IsCompletedCommand("조합(드라이버심(-), 드라이버손잡이)"), Is.True);
            Act("punchClock", "살펴보기");
            Assert.That(game.Data["공구"].value.id, Is.EqualTo("flatDriver"));
            var beforeRepair = game.FieldAudio("guardPost");
            Assert.That(beforeRepair.Page().Lines.Any(l => l.Origin?.X == 24 && l.Origin.Y == 31), Is.True);
            Assert.That(game.Execute("대상.조사하기()").Success, Is.True);
            var machine = game.ActiveInspection;
            var closedDrawing = machine.Drawing;
            game.InspectPart(330, 268);
            Assert.That(game.InspectionTools(), Is.Null);
            game.InspectPart(470, 205);
            var prompt = game.InspectionTools();
            var tools = prompt.Complete(prompt.Prefix);
            Assert.That(tools.Any(c => c.Label.Contains("십자드라이버")), Is.EqualTo(!alternate));
            var flat = tools.Single(c => c.Label.Contains("일자드라이버"));
            Assert.That(flat.Replacement, Does.EndWith("분해하기(공구)"));
            Assert.That(game.UseInspectionTool(prompt, prompt.Prefix + "driverGrip)", "").Success, Is.False);
            ExecutionResult sent = alternate ? game.ExecuteLinkedInput("대상.분해하기(공구)", "대상.분해하기(공구)") :
                game.UseInspectionTool(prompt, flat.Replacement, prompt.Draft.Text + "공구)");
            Assert.That(sent.Success, Is.True, sent.Message);
            Assert.That(game.UseInspectionTool(prompt, flat.Replacement, "").Success, Is.False);
            game.Tick(0.4);
            Assert.That(machine.Drawing, Is.SameAs(closedDrawing));
            Assert.That(machine.PartAt(330, 268), Is.EqualTo("cover"));
            if (readBinding) Reload();
            game.Tick(0.7);
            if (readBinding)
            {
                Assert.That(game.ActiveInspection, Is.Null);
                Assert.That(game.Execute("대상.조사하기()").Success, Is.True);
                machine = game.ActiveInspection;
            }
            Assert.That(machine.Drawing, Is.Not.SameAs(closedDrawing));
            Assert.That(machine.State, Is.EqualTo("case.c01.response.openCover"));
            Assert.That(machine.PartAt(470, 205), Is.Not.EqualTo("screw"));
            Assert.That(machine.PartAt(330, 268), Is.EqualTo("jammedTape"));
            Assert.That(game.FieldMap().Single(r => r.Id == "guardPost").Last.contacts.Single(c => c.id == "punchClock").form,
                Is.EqualTo("덮개 열림"));
            Assert.That(game.IsDiscovered("punchTape"), Is.False);
            Assert.That(game.GetTrigger("case.c01.response.paperJam"), Is.False);
            Assert.That(game.UseInspectionTool(prompt, flat.Replacement, "").Success, Is.False);
            Assert.That(game.Execute("대상.분해하기(공구)").Success, Is.False);
            Assert.That(game.Execute("punchTape.read()").Success, Is.False);
            machine.Show(EvidenceSide.Back);
            game.InspectPart(330, 268);
            Assert.That(game.IsDiscovered("punchTape"), Is.False);
            machine.Show(EvidenceSide.Front);
            if (alternate)
            {
                Reload();
                Assert.That(game.Execute("대상.조사하기()").Success, Is.True);
                machine = game.ActiveInspection;
                Assert.That(machine.PartAt(330, 268), Is.EqualTo("jammedTape"));
            }
            var pickup = game.InspectPart(330, 268);
            Assert.That(pickup.Success, Is.True, pickup.Message);
            Assert.That(machine.ReferenceId, Is.EqualTo("punchTape"));
            Assert.That(machine.PartAt(330, 268), Is.EqualTo("emptyGuide"));
            Assert.That(game.IsDiscovered("punchTape"), Is.True);
            Assert.That(game.GetTrigger("case.c01.response.paperJam"), Is.True);
            int records = game.Observations.Count();
            game.InspectPart(330, 268);
            Assert.That(machine.ReferenceId, Is.Empty);
            Assert.That(game.Observations.Count(), Is.EqualTo(records));
            game.CloseInspection();
            Assert.That(game.Execute("임시 = 조합(flatBit, driverGrip)").Success, Is.True);
            if (alternate) game.Free("임시");
            else Assert.That(game.Execute("임시 = guardKey").Success, Is.True);
            WaitForFieldReport();
            if (alternate) Assert.That(game.Data.ContainsKey("임시"), Is.False);
            else Assert.That(game.Data["임시"].value.id, Is.EqualTo("guardKey"));
            Assert.That(game.Execute("보관 = 조합(flatBit, driverGrip)").Success, Is.True);
            int variable = game.Data["보관"].id;
            int folder = game.CreateLibraryFolder("경비실");
            game.MoveLibraryVariable(variable, folder);
            game.RenameLibraryVariable(variable, "예비공구");
            Reload();
            WaitForFieldReport();
            var afterRepair = game.FieldAudio("guardPost").Page();
            Assert.That(afterRepair.Lines.Any(l => l.Text.Contains("초침")), Is.True);
            Assert.That(beforeRepair.Page().Lines.Any(l => l.Text.Contains("초침")), Is.False);
            Assert.That(game.Data["예비공구"].folderId, Is.EqualTo(folder));
            Assert.That(game.Data["예비공구"].value.id, Is.EqualTo("flatDriver"));
            Assert.That(game.Data.ContainsKey("보관"), Is.False);
            Assert.That(game.Execute("대상.조사하기()").Success, Is.True);
            Assert.That(game.ActiveInspection.PartAt(330, 268), Is.EqualTo("emptyGuide"));
            game.CloseInspection();
            Act("passLedger", "읽기");
            Act("punchTape", "읽기");
            Assert.That(game.IsDiscovered("gateRecord"), Is.False);
            CaseReportView page = game.GetCaseReport("c01");
            Assert.That(game.SetCaseReportAnswer("c01", page.pageId, page.questions[1].slots[1].id, "punchTape"), Is.True);
            Assert.That(game.SubmitCaseReportPage("c01", page.pageId).feedback, Does.Contain("작업자"));
            if (readBinding)
            {
                Act("passLedger", "조사하기");
                Assert.That(game.ActiveInspection.Paper, Is.True);
                game.InspectPart(403, 320);
                Assert.That(game.IsDiscovered("returnStub"), Is.False);
                game.ActiveInspection.Turn(1);
                Assert.That(game.ActiveInspection.PartAt(490, 320), Is.EqualTo("fold"));
                Assert.That(game.IsDiscovered("returnStub"), Is.False);
                var answer = game.InspectPart(490, 320);
                Assert.That(answer.Success, Is.True, answer.Message);
                Assert.That(game.ActiveInspection.ReferenceId, Is.EqualTo("returnStub"));
                Assert.That(game.IsDiscovered("returnStub"), Is.True);
                Assert.That(game.IsIdentityOnly("returnStub"), Is.False);
                Assert.That(game.GetTrigger("case.c01.response.ledgerBinding"), Is.True);
                game.CloseInspection();
                Reload();
                int before = game.Observations.Count();
                Act("passLedger", "조사하기");
                game.ActiveInspection.Show(EvidenceSide.Back);
                Assert.That(game.InspectPart(490, 320).Message, Is.EqualTo(answer.Message));
                Assert.That(game.Observations.Count(), Is.EqualTo(before));
                game.CloseInspection();
                Act("returnStub", "대조하기", "punchTape");
                Assert.That(game.GetTrigger("case.c01.response.returnCompare"), Is.True);
            }
            else if (alternate) Act("passLedger", "대조하기", "punchTape");
            else Act("punchTape", "대조하기", "passLedger");
            Act("Daniel", "제시하기", "gateRecord");
            Assert.That(game.IsDiscovered("deliveryLog") || game.IsDiscovered("cbLog"), Is.False);
        }

        [Test]
        public void OlderDocumentSaveRetainsItsTapeWithoutGrantingOtherRecordings()
        {
            Start();
            game.Discover("cassette", "이전 저장", true);
            KernelSnapshot save = game.Capture();
            save.voiceAliases = null;
            save.entities.Single(e => e.id == "cassette").schemaId = "Document";
            EntitySnapshot speaker = save.entities.Single(e => e.id == "June");
            speaker.values = speaker.values.Where(slot => slot.name != "voice").ToArray();
            game = scenario.CreateRuntime();
            game.Restore(save);
            Assert.That(game.CanReviewRecording("tape"), Is.False);
            Assert.That(game.IsDiscovered("June"), Is.False);
            Act("cassette", "재생하기");
            game.ActiveRecording.Next();
            Assert.That(game.ActiveRecording.Current.Label, Does.StartWith("젊은 여성"));
            Assert.That(game.IsDiscovered("June"), Is.False);
        }

        private void InspectFairPhoto(bool numberFirst)
        {
            Assert.That(game.Execute("photo.view()").Success, Is.False);
            Act("hall", "살펴보기");
            Assert.That(game.ViewData("photo").PhotoId, Is.EqualTo("CasePhotos/FairNoon"));
            Act("photo", numberFirst ? "읽기" : "살펴보기");
            var view = game.ActivePhoto;
            Assert.That(view.Mirrored, Is.True);
            Assert.That(game.IsDiscovered("print64"), Is.False);
            Assert.That(game.InspectPhoto(0.45f, 0.53f).Message, Does.Contain("연필"));
            Assert.That(game.InspectPhoto(0.10f, 0.06f).Message, Does.Contain("시계"));
            Assert.That(game.InspectPhoto(0.8f, 0.08f).Message, Does.Contain("간판"));
            Assert.That(game.InspectPhoto(0.46f, 0.7f).Message, Does.Contain("반창고"));
            Assert.That(game.IsDiscovered("print64"), Is.False);
            view.Flip();
            Assert.That(game.InspectPhoto(0.22f, 0.08f).Message, Does.Contain("HALCYON"));
            void Inspect(bool badge)
            {
                float x = badge ? 0.55f : 0.90f, y = badge ? 0.53f : 0.06f;
                var response = game.InspectPhoto(x, y);
                Assert.That(response.Success, Is.True, response.Message);
                Assert.That(response.Message, Does.Contain(badge ? "64" : "48분"));
            }
            Inspect(numberFirst);
            Assert.That(game.IsDiscovered("print64"), Is.False);
            game.ClosePhoto();
            Assert.That(game.InspectPhoto(0.55f, 0.53f).Success, Is.False);
            Reload();
            Assert.That(game.ActivePhoto, Is.Null);
            Assert.That(game.Execute("정오의행사사진.보기()").Success, Is.True);
            game.ActivePhoto.Flip();
            Inspect(!numberFirst);
            Assert.That(game.IsDiscovered("print64"), Is.True);
            int observations = game.Observations.Count();
            Inspect(!numberFirst);
            Assert.That(game.Observations.Count(), Is.EqualTo(observations));
            game.ClosePhoto();
        }

        [Test]
        public void EarlierDocumentSavesCanInspectAReceivedPhotographButNotAnUnseenOne()
        {
            Start();
            void RestoreDocument()
            {
                KernelSnapshot saved = game.Capture();
                saved.entities.Single(e => e.id == "photo").schemaId = "Document";
                saved.observations = saved.observations.Where(o => o.subjectId != "photo" || o.field != "image").ToArray();
                game = scenario.CreateRuntime();
                game.Restore(saved);
            }
            RestoreDocument();
            Assert.That(game.IsDiscovered("photo"), Is.False);
            game.Discover("photo", "이전 저장", true);
            RestoreDocument();
            Assert.That(game.ViewData("photo").PhotoId, Is.EqualTo("CasePhotos/FairNoon"));
            Assert.That(game.Entity("photo").Kind, Is.EqualTo(DataKind.Photo));
        }

        private void ReachFrontDesk()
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
            Submit("c01", "VictorHale", "terms", "hall");
            Assert.That(game.GetCaseReport("c01").waiting, Is.True);
            Assert.That(game.GetCaseReport("c01").lead, Does.Contain("접수 직원"));
            Assert.That(game.Execute("화면.수사기록(1)").Message, Does.Not.Contain("주최 측은 어떻게"));
            Act("hall", "진입하기");
            Act("Chloe", "질문하기", "VictorHale");
        }

        [Test]
        public void MissionMailDeliversALooseDiskAndDoesNotChangeTheWorkingDirectory()
        {
            scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            game = scenario.CreateRuntime();
            Assert.That(game.Floppies, Is.Empty);
            game.Store("기록", Datum.Text("준비"));
            EntityAssetTests.FinishTutorialAndReceiveFirstMission(game);
            var disk = game.Floppies.Single();
            Assert.That(disk.Code, Is.EqualTo("A01"));
            Assert.That(game.EnclosedDisk("government-first-mission").id, Is.EqualTo(disk.id));
            Assert.That(game.EnclosedDisk("government-intro"), Is.Null);
            Assert.That(game.IsMailRead("government-first-mission"), Is.False);
            Assert.That(game.MountedDisk(false), Is.Null);
            game.ReadMail("government-first-mission");
            game.AcceptMail("government-first-mission");
            Assert.That(game.MountedDisk(false), Is.Null);
            Assert.That(game.Data["기록"].value.text, Is.EqualTo("준비"));
            game.SetItemStorage(disk.id, "desk.Drawer_1");
            game.InsertDisk(disk.id);
            Assert.That(game.StoredItems.Any(s => s.itemId == disk.id), Is.False);
            Assert.That(game.Data.ContainsKey("기록"), Is.False);
            Assert.Throws<CommandException>(() => game.LabelDisk(disk.id, "  "));
            game.LabelDisk(disk.id, "오후 세 시");
            int folder = game.CreateLibraryFolder("명부");
            game.Store("기록", Datum.Text("행사장"));
            int id = game.Data["기록"].id;
            game.MoveLibraryVariable(id, folder);
            game.CopyLibraryVariable(id);
            game.EjectDisk(false);
            game.SetItemStorage(disk.id, "desk.Drawer_2");
            Reload();
            Assert.That(game.MountedDisk(false), Is.Null);
            Assert.That(game.Data["기록"].value.text, Is.EqualTo("준비"));
            Assert.That(game.LibraryFolders, Is.Empty);
            Assert.Throws<CommandException>(() => game.PasteLibraryVariable("기록"));
            game.PasteLibraryVariable("사본");
            Assert.That(game.Data["사본"].value.text, Is.EqualTo("행사장"));
            Assert.That(game.StoredItems.Single(s => s.itemId == disk.id).containerId, Is.EqualTo("desk.Drawer_2"));
            game.InsertDisk(disk.id);
            Assert.That(game.MountedDisk(false).title, Is.EqualTo("오후 세 시"));
            Assert.That(game.LibraryFolders.Single().name, Is.EqualTo("명부"));
            Assert.That(game.Data["기록"].id, Is.EqualTo(id));
            Assert.That(game.Data["기록"].folderId, Is.EqualTo(folder));
            Assert.That(game.Data.ContainsKey("사본"), Is.False);
        }

        [Test]
        public void PreDriveLibraryOpensInMemoryWithoutGuessingWhichCaseOwnsItsVariables()
        {
            ReachFrontDesk();
            Act("OfficialAttendance", "살펴보기");
            Mount("A01");
            Mount("B01");
            game.ImportLibraryFile("printCache", "사본");
            var save = game.Capture();
            save.floppies = null;
            save.mountedA = save.mountedB = null;
            game.Restore(save);
            Assert.That(game.MountedDisk(false), Is.Null);
            Assert.That(game.MountedDisk(true), Is.Null);
            Assert.That(game.DiskUsedKB, Is.EqualTo(640));
            game.CopyLibraryVariable(game.Data["사본"].id);
            Mount("A01");
            Reload();
            game.PasteLibraryVariable("이전파일");
            Assert.That(game.DiskUsedKB, Is.EqualTo(640));
            Assert.That(game.OnDisk("formReader"), Is.False);
            Mount("B01");
            Assert.That(game.ProgramInputs("queueIndex").Single().file.name, Is.EqualTo("이전파일"));
        }

        [Test]
        public void PrintQueueAnalysisCanExplainTheAttendanceChangeWithoutTheManualOrWard()
        {
            ReachFrontDesk();
            game.Language = CommandLocale.Korean;
            Assert.That(game.AvailableFiles, Is.Empty);
            Act("OfficialAttendance", "살펴보기");
            Assert.That(game.AvailableFiles.Select(f => f.Id), Is.EquivalentTo(new[] { "printCache", "formReader", "queueIndex" }));
            Assert.That(game.DiskUsedKB, Is.Zero);
            Assert.That(game.MountedDisk(false), Is.Null);
            Assert.That(game.MountedDisk(true), Is.Null);
            Assert.Throws<CommandException>(() => game.ImportLibraryFile("printCache", "사본"));
            Mount("A01");
            Mount("B01");
            int folder = game.CreateLibraryFolder("접수대");
            game.ImportLibraryFile("queueIndex", "색인", folder);
            game.ImportLibraryFile("formReader", "복원", folder);
            game.ImportLibraryFile("printCache", "사본", folder);
            Assert.That(game.DiskUsedKB, Is.EqualTo(640));
            Assert.That(game.ProgramUsedKB, Is.EqualTo(512));
            Assert.That(game.RunningProgram, Is.Null);
            Assert.That(game.ProgramInputs("queueIndex").Single().minutes, Is.EqualTo(2));
            string scan = "목록 = 색인.실행(사본)";
            var submitted = game.ExecuteLinkedInput(scan, scan);
            Assert.That(submitted.Success, Is.True, submitted.Message);
            Assert.That(game.DiskScratchKB, Is.EqualTo(128));
            Assert.That(game.Threads.All(t => t.State == AgentState.Ready), Is.True);
            Assert.That(game.Execute("색인.실행(사본)").Success, Is.False);
            Assert.That(game.IsDiscovered("jobIndex"), Is.False);
            game.Tick(0.5);
            Reload();
            game.Language = CommandLocale.Korean;
            Assert.That(game.RunningProgram.remainingMinutes, Is.EqualTo(1.5).Within(0.001));
            Assert.That(game.Data["사본"].folderId, Is.EqualTo(folder));
            game.Tick(1.6);
            Assert.That(game.DiskScratchKB, Is.Zero);
            Assert.That(game.Data["목록"].value.id, Is.EqualTo("jobIndex"));
            Assert.That(game.IsDiscovered("queueLines"), Is.False);
            Assert.That(game.LastProgramReport, Does.Contain("045").And.Not.Contain("[["));
            Assert.That(game.TerminalConsoleTranscript().Content.Spans.Any(s => s.Id == "jobIndex"), Is.True);
            game.DeleteLibraryVariable(game.Data["색인"].id);
            Assert.That(game.DiskUsedKB, Is.EqualTo(640));
            Assert.That(game.AvailableFile("queueIndex"), Is.Not.Null);
            string recover = "행 = 복원.실행(사본)";
            Assert.That(game.ExecuteLinkedInput(recover, recover).Success, Is.True);
            Assert.That(game.DiskFreeKB, Is.EqualTo(560));
            Assert.That(game.ProgramUsedKB, Is.EqualTo(896));
            Act("Rachel", "질문하기", "VictorHale");
            Assert.That(game.RunningProgram, Is.Not.Null);
            Assert.That(game.IsDiscovered("queueLines"), Is.False);
            game.Tick(4);
            Assert.That(game.Data["행"].value.id, Is.EqualTo("queueLines"));
            Assert.That(game.IsDiscovered("formMatch"), Is.False);
            Assert.That(game.IsDiscovered("rules") || game.IsDiscovered("wardNote"), Is.False);
            Act("queueLines", "대조하기", "jobIndex");
            Submit("c01", "terms", "OfficialAttendance", "formMatch");
            Assert.That(game.GetCaseReport("c01").waiting, Is.True);
            Act("Evelyn", "제시하기", "formMatch");
            Assert.That(game.IsDiscovered("wardNote"), Is.True);
        }

        private void First(bool workshop = false)
        {
            ReachFrontDesk();
            if (!alternate) Act("Chloe", "제시하기", "OfficialAttendance");
            Act("Evelyn", "제시하기", "OfficialAttendance");
            Act("Rachel", "질문하기", "VictorHale");
            InspectFairPhoto(alternate || workshop);
            if (!alternate) Act("Rachel", "제시하기", "badge");
            Reject("c01", 2, "badge", "OfficialAttendance", alternate ? "rules" : "wardNote");
            Act("OfficialAttendance", "살펴보기");
            Mount("A01");
            Analyze("queueIndex", "printCache", null, "jobIndex", 2);
            Analyze("formReader", "printCache", null, "queueLines", 4);
            Act("jobIndex", "대조하기", "queueLines");
            Submit("c01", alternate ? "terms" : "badge", "OfficialAttendance", "formMatch");
            if (alternate)
            {
                CaseReportView receipt = game.GetCaseReport("c01");
                Assert.That(receipt.waiting, Is.True);
                Assert.That(receipt.questions, Is.Empty);
                Assert.That(receipt.lead, Does.Contain("우산"));
                Reload();
                Assert.That(game.GetCaseReport("c01").lead, Is.EqualTo(receipt.lead));
                Act("Chloe", "제시하기", "OfficialAttendance");
            }
            Assert.That(game.GetCaseReport("c01").pageId, Is.EqualTo("departure"));
            Assert.That(game.GetCaseReport("c01").lead, Is.Null.Or.Empty);
            Act("Maggie", "제시하기", "cab");
            Act("Rachel", "제시하기", "cab");
            if (explore)
            {
                Act("Evelyn", "제시하기", "cab");
                Act("cab", "읽기");
                Act("Chloe", "제시하기", "freightSlip");
                Act("badge", "대조하기", "cab");
                Act("cab", "대조하기", "badge");
                Act("Maggie", "제시하기", "photo");
                Act("Rachel", "제시하기", "photo");
            }
            Reject("c01", 2, "tie", "freightSlip", "print64");
            if (traceArchives)
            {
                Inspect("badge", EvidenceSide.Back, 240, 135, "pin");
                Act("print64", "대조하기", "clipTicket");
                Act("Rachel", "제시하기", "holder");
            }
            else Act("Rachel", "제시하기", "print64");
            Submit("c01", alternate ? "tie" : "duplicate", "freightSlip", traceArchives ? "holder" : "photoWitness");
            Act("demo", "살펴보기");
            Assert.That(game.GetTrigger("case.c01.response.handkerchief"), Is.EqualTo(traceArchives));
            Act("h17", "읽기");
            if (alternate) Act("garage", "살펴보기");
            else Act("Daniel", "대화하기");
            if (alternate) Act("Evelyn", "제시하기", "h17");
            else Act("annex", "살펴보기");
            if (explore)
            {
                Act("tare", "대조하기", "scale");
                Act("scale", "대조하기", "tare");
                Act("scale", "대조하기", "h17");
                Act("h17", "대조하기", "scale");
            }
            Assert.That(game.IsDiscovered("rescue"), Is.False);
            var order = game.GetCaseReport("c01");
            game.SetCaseReportAnswer("c01", order.pageId, order.questions[1].slots[0].id, "garage");
            game.SetCaseReportAnswer("c01", order.pageId, order.questions[1].slots[1].id, "h17");
            Assert.That(game.SubmitCaseReportPage("c01", order.pageId).feedback, Does.Contain("목소리"));
            Assert.That(game.GetTrigger("hale.truckFirst"), Is.False);
            Assert.That(game.CanReviewRecording("extension17"), Is.True);
            if (explore)
            {
                Act("extension17", "재생하기");
                game.ActiveRecording.Select(3);
                Assert.That(game.ActiveRecording.Current.Label, Does.Contain("중년 남성").And.Not.Contain("헤일"));
                Assert.That(game.ActiveRecording.Current.Text, Does.Contain("매기"));
                Assert.That(game.NameRecordingVoice("전화기에서 먼 쪽"), Is.True);
                game.CloseRecording();
            }
            Submit("c01", explore ? "weight" : "tare", "scale", alternate ? "garage" : "annex", explore ? "extension17" : "callSheet");
            Assert.That(game.GetCaseReport("c01").waiting, Is.True);
            if (alternate)
            {
                Reload();
                Assert.That(game.GetTrigger("hale.truckFirst"), Is.True);
                Act("garage", "확보하기");
                Assert.That(game.IsDiscovered("rescue"), Is.False);
                if (explore) Act("Ives", "제시하기", "scale");
                else Act("Ives", "대화하기");
            }
            else
            {
                Act("tare", "대조하기", "scale");
                Assert.That(game.IsDiscovered("Ives"), Is.False);
            }
            Act("annex", "진입하기");
            Submit("c01", alternate ? "sealRoll" : "weight", "rescue");
            Act("Maggie", "제시하기", "rescue");
            if (explore) Act("Maggie", "대화하기");
            Act("VictorHale", "대화하기");
            Act("Daniel", "제시하기", "rescue");
            Assert.That(game.IsDiscovered("wire"), Is.False);
            Act("annex", alternate ? "확보하기" : "살펴보기");
            Act("Daniel", "제시하기", "latch");
            Assert.That(game.IsDiscovered("danielWord"), Is.False);
            InvestigateGuardRoom();
            if (explore)
            {
                Act("Ives", "제시하기", "walkout");
                Act("garage", "진입하기");
            }
            else if (alternate) Act("garage", "진입하기");
            else Act("Rachel", "제시하기", "walkout");
            if (explore)
            {
                Act("Daniel", "제시하기", "deliveryLog");
                Act("Maggie", "제시하기", "walkout");
            }
            Reject("c01", 3, "walkout", "latch", "Daniel", explore ? "cbLog" : "deliveryLog");
            Submit("c01", "walkout", "latch", "Daniel", "gateRecord");
            Act("Daniel", "제시하기", "latch");
            if (alternate) Act("Reed", "질문하기", "Daniel");
            else Act("Daniel", "질문하기", "VictorHale");
            Act("Reed", "제시하기", "wire");
            Act("Maggie", "제시하기", "wire");
            if (explore) Act("VictorHale", "제시하기", "bank");
            Submit("c01", "feeGuide", "invoice", "bank");
            Act("Maggie", "제시하기", "invoice");
            if (alternate)
            {
                Act("VictorHale", "제시하기", "invoice");
                Act("Maggie", "제시하기", "sample");
            }
            else Act("Reed", "제시하기", "sample");
            if (explore)
            {
                Act("VictorHale", "제시하기", "sample");
                Act("Maggie", "제시하기", "collection");
            }
            Submit("c01", "danielWord", "collection", alternate ? "reedMemo" : "sale");
        }

        private void AwaitWalkIn(string id)
        {
            game.Tick(.05);
            if (game.CurrentAppointment == null && game.Minute > ClinicHours.LunchStart - 8 && game.Minute < ClinicHours.LunchEnd)
                game.Tick(ClinicHours.LunchEnd - game.Minute + .05);
            if (game.CurrentAppointment == null && game.NextAppointment?.startMinute - game.Minute < 8)
                game.WaitForNextAppointment();
            if (game.CurrentAppointment != null && !game.CurrentAppointment.id.StartsWith("walkin:"))
            {
                CompleteVisit();
                game.Tick(.05);
            }
            Assert.That(game.CurrentAppointment?.id, Is.EqualTo("walkin:" + id), game.ClockText);
        }

        private void Visit(string id, bool slow = false)
        {
            AwaitWalkIn(id);
            CompleteVisit(slow);
        }

        private void CompleteVisit(bool slow = false, bool recordKeywords = false)
        {
            var visit = game.CurrentAppointment;
            game.AdvanceVisitPresentation(visit.id, VisitPhase.Arriving);
            if (slow) game.Tick(26);
            for (int n = 0; n < 16 && game.CurrentConsultation != null; n++)
            {
                if (recordKeywords && !string.IsNullOrEmpty(game.CurrentConsultation.keyword))
                    game.RecordClue(game.ConsultationIndex);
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

        private void Mount(string code) => game.InsertDisk(game.Floppies.Single(d => d.Code == code).id);

        private void WaitForProgram()
        {
            // Advancing the clock can stop at a clinic appointment before the job finishes.
            for (int step = 0; step < 8 && game.RunningProgram != null; step++)
            {
                if (game.CurrentAppointment != null) CompleteVisit();
                game.Tick(game.RunningProgram.remainingMinutes + 0.01);
            }
            if (game.CurrentAppointment != null) CompleteVisit();
            Assert.That(game.RunningProgram, Is.Null, game.ClockText);
        }

        private void Analyze(string program, string input, string reference, string expected, int minutes, bool resume = false)
        {
            int originalSize = game.DiskUsedKB;
            game.Language = CommandLocale.Korean;
            Mount("B" + game.AvailableFile(program).ProgramDisk.ToString("00"));
            var tool = game.ImportLibraryFile(program, "분석기");
            var file = game.ImportLibraryFile(input, "입력본");
            if (reference != null) game.ImportLibraryFile(reference, "대조본");
            var choice = game.ProgramInputs(program).Single(c => c.file.value.id == input && c.reference?.value.id == reference);
            Assert.That(choice.minutes, Is.EqualTo(minutes));
            if (reference != null)
            {
                Assert.That(game.Complete("분석기.").Any(c => c.Label.Contains("실행(파일, 대조본)")), Is.True);
                Assert.That(game.Complete("분석기.실행(입력본, ").Select(c => c.Replacement), Does.Contain("분석기.실행(입력본, 대조본"));
            }
            var result = game.RunLibraryProgram(tool, file, "분석표", choice.reference);
            Assert.That(result.Success, Is.True, result.Message);
            game.Tick(1);
            Assert.That(game.IsDiscovered(expected), Is.False);
            Assert.That(game.Threads.Any(t => t.State == AgentState.Executing), Is.False);
            if (resume || program == "waveComparator" || program == "systemHack") Reload();
            Assert.That(game.RunningProgram?.referenceId ?? "", Is.EqualTo(reference ?? ""));
            WaitForProgram();
            Assert.That(game.IsDiscovered(expected), Is.True, program + " / " + game.LastProgramReport);
            Assert.That(game.Data["분석표"].value.id, Is.EqualTo(expected));
            game.Free("분석기");
            game.Free("입력본");
            game.Free("대조본");
            game.Free("분석표");
            Assert.That(game.DiskUsedKB, Is.EqualTo(originalSize));
        }

        private void Inspect(string id, EvidenceSide side, int x, int y, string part)
        {
            Act(id, "조사하기");
            var view = game.ActiveInspection;
            Assert.That(view.Show(side), Is.True);
            Assert.That(view.PartAt(x, y), Is.EqualTo(part), id);
            var reply = game.InspectPart(x, y);
            Assert.That(reply.Success, Is.True, reply.Message);
            game.CloseInspection();
        }

        private void MarkSound(string room, string sound)
        {
            if (!game.FieldMap().Single(r => r.Id == room).Live)
                game.MoveThread("thread01", room);
            for (int i = 0; i < 12; i++)
            {
                var clip = game.FieldAudio(room)?.Page().Lines
                    .FirstOrDefault(l => l.Origin?.CanMark == true && l.Text.Contains(sound));
                if (clip != null)
                {
                    Assert.That(game.MarkFieldSound(clip.Origin), Is.True, room);
                    return;
                }
                if (game.CurrentAppointment != null) CompleteVisit();
                game.Tick(1);
            }
            Assert.Fail(room + " / " + sound + " / " + game.ClockText);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ForensicProgramsContributeEvidenceAcrossCasesAndProtectAnExposedTeam(bool useArchives)
        {
            traceArchives = useArchives;
            alternate = highRisk = true;
            First();
            Mount("A01");
            game.LabelDisk(game.MountedId(false), "별관 인수증");
            game.Store("옛기록", game.Reference(game.Entity("h17")));
            if (traceArchives) game.ImportLibraryFile("printCache", "행사사본");
            Second(skipManualComparison: true);
            Third(showPrints: true);
            Fourth(testExposure: true);
            Fifth(protectTeam: true);
        }

        [Test]
        public void EveryPortableCaseItemHasAPhysicalModelInTheClinic()
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            var items = definition.ReadCaseDocuments().SelectMany(doc => doc.objects)
                .Where(item => (item.schema == "Tool" || item.schema == "Item") && item.placement?.fixedObject != true).ToArray();
            Assert.That(items.Select(item => item.id), Contains.Item("nightPass"));
            foreach (var item in items)
            {
                var profile = definition.profiles.Find(item.id) as ToolProfileAsset;
                Assert.That(profile, Is.Not.Null, item.id);
                Assert.That(profile.modelPrefab != null || profile.deskShape != ClinicItemShape.Unassigned, Is.True, item.id);
            }
        }

        [Test]
        public void JuneCanLendHerPassBeforeTheSecondCaseAndCollectItAfterTheFieldReport()
        {
            First();
            AwaitWalkIn("nightwork");
            var id = game.CurrentAppointment.id;
            game.AdvanceVisitPresentation(id, VisitPhase.Arriving);
            game.ReplyToConsultationChoice(0);
            game.Reply();
            Assert.That(game.IsDiscovered("nightPass"), Is.False);
            game.ReplyToConsultationChoice(2);
            game.AdvanceVisitPresentation(id, VisitPhase.Closing);
            game.AdvanceVisitPresentation(id, VisitPhase.Departing);
            Assert.That(game.GetTrigger("june.entrusted"), Is.True);
            Assert.That(game.IsInClinic("nightPass"), Is.True);
            Reload();
            Accept("c02");
            Mount("A02");
            Act("June", "대화하기");
            Assert.That(game.IsDiscovered("roster"), Is.False);
            Assert.That(game.CaseCommandDenial("nightPass", "c02.run_printShift"), Is.Not.Null);
            var thread = game.Threads.First(a => a.State == AgentState.Ready);
            string pass = CommandObjectReference.Write("nightPass");
            string hq = CommandObjectReference.Write("hq");
            Assert.That(game.IsDiscovered("nightPass"), Is.False);
            game.HandItemToThread("nightPass", thread.Id);
            WaitForFieldReport();
            Assert.That(game.ThreadInventory(thread.Id), Contains.Item("nightPass"));
            Assert.That(game.CaseCommandDenial("nightPass", "c02.run_printShift"), Is.Null);
            Act("nightPass", "사용하기", "center");
            Assert.That(thread.PlaceId, Is.EqualTo("center"));
            Assert.That(game.IsDiscovered("roster"), Is.True);
            Assert.That(game.GetTrigger("c02.passPrinted"), Is.True);
            Assert.That(game.GetTrigger("clinic.arrived.passReturn"), Is.False);
            var request = game.Execute(hq + ".물건요청(" + pass + ")");
            Assert.That(request.Success, Is.True, request.Message);
            game.Tick(0.1);
            Reload();
            game.Tick(2);
            AwaitWalkIn("passReturn");
            game.AdvanceVisitPresentation(game.CurrentAppointment.id, VisitPhase.Arriving);
            Assert.Throws<CommandException>(() => game.ReplyToConsultationChoice(0));
            game.ReplyToConsultationChoice(0, "nightPass");
            CompleteVisit();
            Reload();
            Assert.That(game.GetTrigger("june.returned"), Is.True);
            Assert.That(game.FieldLocation("nightPass"), Is.Empty);
            Assert.That(game.IsDiscovered("roster"), Is.True);
            Assert.That(game.CaseCommandDenial("nightPass", "c02.run_printShift"), Is.Not.Null);
        }

        private void Second(bool skipManualComparison = false)
        {
            Visit("nightwork");
            Accept("c02");
            Mount("A02");
            Act("June", "대화하기");
            Act("Lyle", "대화하기");
            Act("cassette", "읽기");
            if (!alternate || explore)
            {
                Assert.That(game.CanReviewRecording("tape"), Is.False);
                Act("cassette", "재생");
                var cut = game.ActiveRecording;
                cut.Advance(0.9);
                Assert.That(cut.Current.Label, Does.StartWith("젊은 여성"));
                Assert.That(game.NameRecordingVoice("거절한 사람?"), Is.True);
                Reload();
                Assert.That(game.ActiveRecording, Is.Null);
            }
            if (explore)
            {
                Act("June", "제시하기", "job");
                Act("Lyle", "제시하기", "rent");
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
            if (!alternate || explore)
            {
                Act("tape", "재생하기");
                var source = game.ActiveRecording;
                Assert.That(source.Current.Text, Does.Contain("토요일"));
                Assert.That(source.Current.Alias, Is.Empty);
                source.Next();
                Assert.That(source.Current.Label, Is.EqualTo("거절한 사람?"));
                Assert.That(game.NameRecordingVoice("준"), Is.True);
                Act("cassette", "play");
                var cut = game.ActiveRecording;
                cut.Next();
                Assert.That(cut.Current.Label, Is.EqualTo("준"));
                Assert.That(cut.Current.Text, Is.EqualTo(source.Current.Text));
                Assert.That(cut.Current.Peaks, Is.EqualTo(source.Current.Peaks));
                Assert.That(cut.Lines[2].Peaks, Is.EqualTo(source.Lines[2].Peaks));
                game.CloseRecording();
            }
            Act("cassette", "살펴보기");
            Assert.That(game.AvailableFile("sessionTrace"), Is.Null);
            if (!game.IsDiscovered("tape")) Act("Iris", "제시하기", "booking");
            Act("tape", "살펴보기");
            if (!skipManualComparison)
            {
                if (alternate) Act("cassette", "대조하기", "minutes");
                else Act("tape", "대조하기", "cassette");
                Reject("c02", 1, "tape", "splice");
            }
            Analyze("waveComparator", "copyTrace", "sessionTrace", "waveMatch", 3);
            Assert.That(game.LastProgramReport, Does.Contain("0.80").And.Contain("7.40"));
            if (skipManualComparison) Assert.That(game.IsDiscovered("splice"), Is.False);
            Act("Iris", "제시하기", "waveMatch");
            Submit("c02", alternate ? "minutes" : "tape", "waveMatch");
            Act("center", "살펴보기");
            Act("Finn", "제시하기", "order");
            Act("Iris", "제시하기", alternate ? "order" : "splice");
            Act("Lyle", "제시하기", alternate ? "cassette" : "splice");
            if (explore)
            {
                Act("Iris", "제시하기", "training");
                Act("codes", "대조하기", "order");
                Act("order", "대조하기", "codes");
            }
            Reject("c02", 1, "office", "codes", "order", "cover");
            if (!explore) Act("order", "대조하기", "codes");
            Submit("c02", "office", "wrongTag", "order", "cover");
            Act("Lyle", "제시하기", "order");
            Act("Finn", "제시하기", "voucher");
            Act("Lyle", "제시하기", alternate ? "stampTest" : "voucher");
            Act("Mae", "대화하기");
            Act("Mae", "제시하기", "voucher");
            Assert.That(game.IsDiscovered("stub"), Is.False);
            Act(alternate ? "June" : "Lyle", "제시하기", "errand");
            Assert.That(game.IsDiscovered(alternate ? "queuePromise" : "busNote"), Is.False);
            Act("Mae", "제시하기", alternate ? "busNote" : "queuePromise");
            if (explore)
            {
                Act("Finn", "제시하기", "shiftSlip");
                Act("June", "제시하기", "stub");
            }
            Inspect("cover", EvidenceSide.Back, 340, 240, "flap");
            Analyze("queueIndex", "centerQueue", null, "sortIndex", 2);
            Analyze("formReader", "centerQueue", null, "sortRows", 3);
            Act("sortRows", "대조하기", "sortIndex");
            Act("Mae", "대화하기");
            Assert.That(game.GetTrigger("case.c02.response." + (alternate ? "mitten" : "placeKept")), Is.True);
            if (explore || traceArchives)
            {
                Act("Mae", "제시하기", "voucher");
                Act("Mae", "제시하기", "queueTiming");
                Assert.That(game.GetTrigger("case.c02.response.myNumber"), Is.True);
                Assert.That(game.GetTrigger("case.c02.response.underCarbon"), Is.True);
            }
            Submit("c02", "stampTest", "stub", traceArchives ? "queueTiming" : "shiftSlip", alternate ? "minutes" : "booking");
            Act("Finn", "제시하기", "stub");
            Assert.That(game.GetTrigger("case.c02.response.twice"), Is.EqualTo(traceArchives));
            Act("center", "확보하기");
            if (alternate) Act("Mae", "제시하기", "commission");
            Act("June", "제시하기", "splice");
            Act("June", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain("탈수기가 멎으니까"));
            Act("Owen", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain("제분소 앞"));
            var final = game.GetCaseReport("c02");
            game.SetCaseReportAnswer("c02", final.pageId, final.questions[1].slots[0].id, "voucher");
            Assert.That(game.SubmitCaseReportPage("c02", final.pageId).feedback, Does.Contain("도장"));
            Reject("c02", 1, "order", traceArchives ? "queueTiming" : "stub", "commission");
            if (alternate) Act("queueTiming", "대조하기", "minutes");
            else Act("minutes", "대조하기", "queueTiming");
            Submit("c02", "order", "refusalClock", "commission");
        }

        private void Third(bool showPrints = false)
        {
            Visit("theatreSteps");
            Visit(alternate ? "maeTold" : "maeWait");
            Accept("c03");
            Mount("A03");
            Act("Owen", "대화하기");
            Act("Owen", "제시하기", "flood");
            Submit("c03", "confession", "step");
            Act("theatre", "살펴보기");
            Act("theatre", "진입하기");
            Act("bag", "읽기");
            if (explore)
            {
                Act("Owen", "제시하기", "headline");
                Act("Ben", "제시하기", "step");
                Act("Owen", "제시하기", "cord");
                Act("Nora", "제시하기", "cord");
            }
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
            Act("bag", "살펴보기");
            Analyze("ridgeReader", "handleLift", null, "partialLift", 2);
            Assert.That(game.IsDiscovered("ridgeMatch"), Is.False);
            Act("note", "살펴보기");
            Analyze("ridgeReader", "handleLift", "foldLift", "ridgeMatch", 4);
            Assert.That(game.LastProgramReport, Does.Not.Contain("노라"));
            Act("Ben", "제시하기", showPrints ? "ridgeMatch" : "bag");
            Assert.That(game.CanReviewRecording("take"), Is.True);
            Reject("c03", 1, "headline", "nail", "ridgeMatch");
            Act("step", "살펴보기");
            Assert.That(game.IsDiscovered("stepWave"), Is.False);
            MarkSound("theatre", "쇳소리");
            Reload();
            Act("step", "살펴보기");
            Act("take", "살펴보기");
            Analyze("waveComparator", "radioWave", "stepWave", "stepMatch", 4);
            Act("Owen", "제시하기", "stepMatch");
            Act("Ben", "제시하기", "stepMatch");
            Reject("c03", 2, "headline", "stepMatch", "cord");
            Submit("c03", "headline", "stepMatch", "ridgeMatch");
            Act("Nora", "제시하기", "note");
            Act("Ben", "대화하기");
            if (alternate) Act("Ben", "제시하기", "attest");
            else Act("theatre", "확보하기");
            Assert.That(game.GetTrigger("case.c03.response.doorway"), Is.EqualTo(alternate));
            Submit("c03", "attest", "clockIn", alternate ? "match" : "payStub");
            Assert.That(game.GetCaseReport("c03").IsFinal, Is.False);
            Act("Nora", "제시하기", "payStub");
            if (explore)
            {
                Act("Nora", "제시하기", "clockIn");
                Act("Mira", "제시하기", "bill");
                Act("Owen", "제시하기", "therapy");
                Act("Nora", "제시하기", "therapy");
                Act("confession", "대조하기", "therapy");
                Act("therapy", "대조하기", "confession");
            }
            const string noticeId = "case.supplement.mail";
            const string nextCase = "case.c04.mail";
            string CaseEntry() => game.Execute("화면.수사기록()").Message.Split('\n').Single(line => line.StartsWith("CASE 03"));
            bool Delivered(string id) => game.Inbox(Mailbox.Kernel).Any(mail => mail.id == id);

            Assert.That(game.GetCaseReport("c03").IsFinal, Is.True);
            Reject("c03", 1, "Nora", "note");
            Act("Nora", "제시하기", "ridgeMatch");
            Submit("c03", "Nora", "payWindow");
            var original = game.ReviewedAnswers("c03").Select(row => row.Answer).ToArray();
            Assert.That(original, Has.Length.EqualTo(12));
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
            if (!alternate || explore)
            {
                Act("Mira", "제시하기", "therapy");
                Act("Allen", "제시하기", "releaseScope");
                Act("Allen", "제시하기", "fax");
            }
            if (alternate)
            {
                Act("Allen", "제시하기", "handover");
                Act("Mira", "제시하기", "leaf");
            }
            CaseReportView report = game.GetCaseReport("supplement");
            game.SetCaseReportAnswer("supplement", report.pageId, report.questions[0].slots[0].id, "register");
            Assert.That(game.SubmitCaseReportPage("supplement", report.pageId).accepted, Is.False);
            Assert.That(game.GetTrigger("records.full"), Is.False);
            Reload();
            Assert.That(game.ReviewedAnswers("c03").Select(row => row.Answer), Is.EqualTo(original));
            Assert.That(game.ReportForMail(noticeId).questions[0].slots[0].selectedEntityId, Is.EqualTo("register"));
            Assert.That(CaseEntry(), Does.Contain("최종 보고서 반려"));
            Assert.That(Delivered(nextCase), Is.False);
            Reject("supplement", 1, "register", alternate ? "handover" : "fax", "releaseScope", "leaf");
            Assert.That(game.GetTrigger("records.full"), Is.False);
            string present = CommandObjectReference.Write("Mira") + ".제시하기(" + CommandObjectReference.Write("fax") + ")";
            Assert.That(game.ExecuteLinkedInput(present, present).Success, Is.False);
            Assert.That(game.IsDiscovered("pairedReceipt"), Is.False);
            Inspect("outbox", EvidenceSide.Back, 300, 305, "routing");
            Act("Mira", "제시하기", "fax");
            Submit("supplement", alternate ? "register" : "export", "pairedReceipt", "releaseScope", "leaf");
            Assert.That(Delivered(nextCase), Is.True);
            Assert.That(CaseEntry(), Does.EndWith("종결"));
            Assert.That(game.ReviewedAnswers("c03").Select(row => row.Answer), Is.EqualTo(original));
            Assert.That(game.ReviewedAnswers("supplement").Count(), Is.EqualTo(4));
            Assert.That(game.GetTrigger("records.full"), Is.EqualTo(alternate));
            Assert.That(game.ReviewedAnswers("c01").Count(), Is.EqualTo(25));
            Assert.That(game.ReviewedAnswers("c01").First().Details, Does.Contain("Meridian"));
            if (alternate) Assert.That(game.Inbox(Mailbox.Clinic).Any(m => m.id == "dispatch-03"), Is.True);
            else Visit("returnVisit");
        }

        private void RecoverBeds()
        {
            Act("vacancy", "살펴보기");
            Mount("B02");
            var file = game.ImportLibraryFile("bedJournal", "집계본");
            var scan = game.ProgramInputs("historyReader").Single();
            Assert.That(scan.ramKB, Is.EqualTo(384));
            Assert.That(scan.minutes, Is.EqualTo(2));
            Assert.That(game.RunMountedProgram("historyReader", file, "구간표").Success, Is.True);
            Assert.That(game.ConsoleOccupied, Is.False);
            game.Tick(2.01);
            Assert.That(game.Data["구간표"].value.id, Is.EqualTo("bedOffsets"));
            Assert.That(game.LastProgramReport, Does.Contain("이전 값 미상").And.Not.Contain("B-9"));
            Assert.That(game.IsDiscovered("priorBeds"), Is.False);

            // Leave a real consultation window for this exercise. Starting just before lunch
            // would finish the entire job during the break, when walk-ins cannot arrive.
            if (game.Minute > ClinicHours.LunchStart - 8 && game.Minute < ClinicHours.LunchEnd)
            {
                game.Tick(ClinicHours.LunchEnd - game.Minute + 0.05);
                if (game.CurrentAppointment != null) CompleteVisit();
            }
            // Dispatch first. The agent can finish while the terminal has relinquished its RAM.
            game.DispatchAction("thread01", game.Entity("Holt"), "present", game.Reference(game.Entity("copyJ")));
            var choice = game.ProgramInputs("historyReader").Single(c => c.reference != null);
            Assert.That(choice.ramKB, Is.EqualTo(896));
            Assert.That(choice.minutes, Is.EqualTo(24));
            var answer = game.RunMountedProgram("historyReader", file, "원문", choice.reference);
            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(game.ConsoleOccupied, Is.True);
            Assert.That(game.Execute("메모 = 1").Success, Is.False);
            AwaitWalkIn("borrowedTime");
            game.AdvanceVisitPresentation(game.CurrentAppointment.id, VisitPhase.Arriving);
            game.Tick(3);
            Assert.That(game.RunningProgram.remainingMinutes, Is.LessThan(22));
            Assert.That(game.PendingFieldReportCount, Is.EqualTo(1));
            Assert.That(game.TerminalConsoleTranscript().Content.Spans.Select(s => s.Id), Does.Not.Contain("closing"));
            Assert.That(game.IsDiscovered("priorBeds"), Is.False);
            Reload();
            Assert.That(game.ConsoleOccupied, Is.True);
            Assert.That(game.PendingFieldReportCount, Is.EqualTo(1));
            CompleteVisit();
            game.Tick(game.RunningProgram.remainingMinutes + .01);
            Assert.That(game.ConsoleOccupied, Is.False, game.ClockText);
            Assert.That(game.PendingFieldReportCount, Is.Zero);
            Assert.That(game.LastProgramReport, Does.Contain("서명한 날 제가").And.Contain("B-9 전원 배정"));
            Assert.That(game.TerminalConsoleTranscript().Content.Spans.Select(s => s.Id), Does.Contain("closing").And.Contain("priorBeds"));
            Assert.That(game.Data["원문"].value.id, Is.EqualTo("priorBeds"));
            game.Free("집계본");
            game.Free("구간표");
        }

        private void Fourth(bool testExposure = false)
        {
            Accept("c04");
            Mount("A04");
            Act("Ray", "대화하기");
            Assert.That(game.TerminalConsoleTranscript().Text, Does.Contain(alternate ? "일곱 분" : "네 분"));
            Act("city", "대조하기", "change");
            if (explore) Act("change", "대조하기", "city");
            Submit("c04", "pair", "change");
            Act("Ray", "제시하기", "change");
            if (explore) Act("copyJ", "읽기");
            if (alternate) Act("Ray", "제시하기", "city");
            else Act("bus", "살펴보기");
            string destination = alternate ? "signed" : "voices";
            Reject("c04", 1, destination, "copyJ");
            Act("bus", "확보하기");
            Inspect("dispatchBox", EvidenceSide.Front, 360, 280, "keyhole");
            Assert.That(game.IsDiscovered("routeFax"), Is.False);
            Act("dispatchBox", "열기", "routeKey");
            Inspect("dispatchBox", EvidenceSide.Front, 315, 200, "fileStrip");
            Analyze("queueIndex", "routeFax", null, "riderIndex", 2);
            Submit("c04", destination, "riderIndex");
            RecoverBeds();
            if (traceArchives)
            {
                Act("Holt", "제시하기", "riderIndex");
                Act("Lena", "제시하기", "priorBeds");
            }
            else Act("Holt", "제시하기", alternate ? "copyJ" : "vacancy");
            if (alternate)
            {
                Act("Ray", "제시하기", "vacancy");
                Act("Lena", "제시하기", "prepaid");
            }
            else Act("Lena", "제시하기", "vacancy");
            if (explore)
            {
                Act("Lena", "제시하기", "city");
                Act("Ray", "제시하기", "closing");
                Act("hold", "대조하기", "vacancy");
                Act("vacancy", "대조하기", "hold");
                Act("Lena", "제시하기", "bedOffer");
            }
            Reject("c04", 1, "vacancy", explore ? "prepaid" : alternate ? "auditBed" : "hold", "closing");
            Submit("c04", "vacancy", "priorBeds", "closing");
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
            Assert.That(game.CanReviewRecording("admission"), Is.True);
            Submit("c04", alternate ? "admission" : "approval", "broadcast");
            Act("broadcast", "전송하기");
            Assert.That(game.IsDiscovered("repeal"), Is.False);
            Act("acks", "살펴보기");
            Analyze("telegramReader", "dispatchBundle", null, "dispatchLog", 3);
            Assert.That(game.LastProgramReport, Does.Contain("51/09 재송"));
            Assert.That(game.IsDiscovered("Sol"), Is.False);
            if (testExposure)
            {
                Act("dispatchLog", "대조하기", "acks");
                Assert.That(game.IsDiscovered("relay"), Is.False);
            }
            else if (alternate)
            {
                Act("headOffice", "확보하기");
                Act("Holt", "제시하기", "acks");
            }
            else Act("Ray", "제시하기", "acks");
            Act("acks", "읽기");
            Assert.That(game.IsDiscovered("feedLog"), Is.False);
            MarkSound("headOffice", "롤러");
            Act("acks", "읽기");
            if (traceArchives) Act("Ray", "제시하기", "feedLog");
            Act("Sol", "대화하기");
            Assert.That(game.GetTrigger("case.c04.response.callFromBus"), Is.EqualTo(traceArchives));
            Reject("c04", 0, "acks", "dispatchLog", "Sol", "lastOrder");
            if (!testExposure) Reject("c04", 1, "feedLog", "relay", "Sol", "lastOrder");
            Reject("c04", 3, "feedLog", "dispatchLog", "Sol", "southern");
            Submit("c04", "feedLog", "dispatchLog", "Sol", "lastOrder");
            Assert.That(game.GetCaseReport("c04").waiting, Is.True);
            Act("Sol", "제시하기", "broadcast");
            Act("Lena", "대화하기");
            Submit("c04", alternate ? "arrival" : "received", "repeal");
            Assert.That(game.Execute("화면.수사기록()").Message, Does.Not.Contain("05"));
            Assert.That(game.Inbox(Mailbox.Kernel).Any(m => m.id == "case.c05.mail"), Is.False);
            Visit(alternate ? "lateFamily" : "earlyFamily", alternate);
            AwaitWalkIn("lastCaller");
            Reload();
            // A long recovery can push the family visit up against the lunch break.
            // Keep the exposed-team route by stalling on the next visitor if needed.
            Visit("lastCaller", testExposure && game.Suspicion < 5);
            if (testExposure) Assert.That(game.Suspicion, Is.GreaterThanOrEqualTo(5), game.ClockText);
        }

        private void TraceEarlierCases()
        {
            Assert.That(game.AvailableFile("joinReader"), Is.Null);
            Act("sequence", "살펴보기");
            Assert.That(game.OnDisk("joinReader"), Is.False);
            Mount("B03");
            if (traceArchives)
            {
                Mount("A01");
                game.CopyLibraryVariable(game.Data["행사사본"].id);
                Mount("A05");
                game.PasteLibraryVariable("접수대");
            }
            else
            {
                // Older runs could reach the last chapter without ever seeing the files.
                string[] ids = { "printCache", "centerQueue", "clinicSlip", "routeFax" };
                if (explore)
                {
                    var old = game.Capture();
                    old.discoveries = old.discoveries.Where(d => !ids.Contains(d.entityId)).ToArray();
                    old.observations = old.observations.Where(o => !ids.Contains(o.subjectId)).ToArray();
                    game.Restore(old);
                    for (int row = 0; row < ids.Length; row++)
                    {
                        Assert.That(game.AvailableFile(ids[row]), Is.Null);
                        Inspect("archiveSheet", EvidenceSide.Front, 252, 143 + 55 * row, "entry" + row);
                        Assert.That(game.AvailableFile(ids[row]), Is.Not.Null);
                    }
                }
                Assert.That(game.IsDiscovered("linkedLedger"), Is.False);
                game.ImportLibraryFile("printCache", "접수대");
            }
            game.ImportLibraryFile("routeFax", "배차");
            game.ImportLibraryFile("centerQueue", "발송");
            game.ImportLibraryFile("clinicSlip", "납품");
            Assert.That(game.DiskFreeKB, Is.Zero);
            var pairs = game.ProgramInputs("joinReader").ToArray();
            Assert.That(pairs, Has.Length.EqualTo(3));
            Assert.That(pairs.All(c => c.ramKB == 720), Is.True);
            void Join(string source, string reference, string output, string expected)
            {
                var run = game.RunMountedProgram("joinReader", game.Data[source], output, game.Data[reference]);
                Assert.That(run.Success, Is.True, run.Message);
                WaitForProgram();
                Assert.That(game.Data[output].value.id, Is.EqualTo(expected));
            }
            Join("발송", "배차", "업체", "rollTest");
            Assert.That(game.IsDiscovered("delegation"), Is.False);
            var page = game.GetCaseReport("c05");
            game.SetCaseReportAnswer("c05", page.pageId, page.questions[1].slots[0].id, "rollTest");
            Assert.That(game.SubmitCaseReportPage("c05", page.pageId).feedback, Does.Contain("용지"));
            Assert.That(game.GetTrigger("c05.accountsFiled"), Is.False);
            Join("접수대", "배차", "전재", "delegation");
            Reload();
            Join("발송", "납품", "야간", "nightRoute");
            Act("nightRoute", "대조하기", "delegation");
            if (traceArchives) Act("Park", "제시하기", "linkedLedger");
            Assert.That(game.GetTrigger("c05.parkSigned"), Is.EqualTo(traceArchives));
            foreach (string input in new[] { "접수대", "배차", "발송", "납품" }) game.Free(input);
            Assert.That(game.DiskUsedKB, Is.Zero);
        }

        private void Fifth(bool protectTeam = false)
        {
            game.ReadMail("case.c05.mail");
            if (protectTeam)
            {
                Assert.That(game.Floppies.Count(d => !d.program), Is.EqualTo(5));
                Assert.That(game.MountedDisk(false).Code, Is.EqualTo("A04"));
                Assert.That(game.Data.ContainsKey("옛기록"), Is.False);
                Mount("A01");
                Assert.That(game.MountedDisk(false).title, Is.EqualTo("별관 인수증"));
                game.CopyLibraryVariable(game.Data["옛기록"].id);
                Mount("A05");
                Reload();
                game.PasteLibraryVariable("인수증");
                Assert.That(game.Data["인수증"].value.id, Is.EqualTo("h17"));
            }
            else Mount("A05");
            Act("notebook", "읽기");
            Act("directory", "읽기");
            Assert.That(game.Execute("화면.수사기록(1)").LinkedContent.Spans.Select(s => s.Id), Does.Contain("h17"));
            if (alternate) Act("manifest", "대조하기", "scale");
            else Act("manifest", "대조하기", "h17");
            if (explore)
            {
                Act("scale", "대조하기", "manifest");
                Act("h17", "대조하기", "manifest");
                Act("notebook", "살펴보기");
                Act("press", "살펴보기");
                Act("store", "살펴보기");
            }
            var page = game.GetCaseReport("c05");
            game.SetCaseReportAnswer("c05", page.pageId, page.questions[2].slots[0].id, "water");
            Assert.That(game.SubmitCaseReportPage("c05", page.pageId).feedback, Does.Contain("치환문"));
            Assert.That(game.Execute("최종위치 = water").Success, Is.True);
            Submit("c05", alternate ? "secondLoad" : "west", alternate ? "stop" : "commute", "water");
            Act("water", "진입하기");
            Act("window", "살펴보기");
            if (alternate) Act("bed", "읽기");
            else Act("window", "확보하기");
            if (explore)
            {
                Act("platform", "대조하기", "bed");
                Act("bed", "대조하기", "platform");
            }
            if (alternate) Act("waiting", "진입하기");
            else
            {
                Act("platform", "읽기");
                Act("waiting", "살펴보기");
            }
            string upper = alternate ? "glass" : "linen";
            Reject("c05", 2, upper, "lift", alternate ? "list" : "wrist");
            if (!alternate) Act("waiting", "이송하기");
            MarkSound("window", "쇠붙이");
            Inspect("lift", EvidenceSide.Back, 300, 200, "back");
            Assert.That(game.IsDiscovered("twinReport"), Is.False);
            MarkSound("waiting", alternate ? "플라스틱" : "인계 확인");
            Inspect("lift", EvidenceSide.Back, 300, 200, "back");
            Assert.That(game.GetTrigger("case.c05.response.pinAfterRescue"), Is.EqualTo(!alternate));
            Submit("c05", upper, "lift", "twinReport");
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
                Act("archiveK", "대조하기", "prison");
                Act("prison", "대조하기", "archiveK");
                Act("archiveK", "읽기");
                Act("caseLog", "대조하기", "mission");
                Act("appointmentLetter", "읽기");
                Assert.That(game.KnownSummary("oathDeclined"), Does.Contain("송신 n"));
                Assert.That(game.IsDiscovered("oathAccepted"), Is.False);
                Submit("personal", "transfer", "oathDeclined");
            }
            if (!alternate)
            {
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
                Act("mission", "대조하기", "caseLog");
                Act("appointmentLetter", "읽기");
                Assert.That(game.KnownSummary("oathAccepted"), Does.Contain("송신 y"));
                Assert.That(game.IsDiscovered("oathDeclined"), Is.False);
                Submit("personal", "prior", "oathAccepted");
            }
            if (!alternate) Assert.That(game.CanReviewRecording("meeting"), Is.True);
            Reject("c05", 2, "waiting", "sequence", alternate ? "seal" : "meeting");
            Act("seal", "살펴보기");
            Assert.That(game.AvailableFiles.Count(f => f.Id == "ridgeReader"), Is.EqualTo(1));
            Analyze("ridgeReader", "sealPrint", "rollPrint", "sealMatch", 4);
            Assert.That(game.LastProgramReport, Does.Contain("세이지 로웰"));
            Submit("c05", "waiting", "sequence", "sealMatch");
            if (!explore) Act("imprint", "진입하기");
            if (alternate) Act("sequence", "대조하기", "therapy");
            else Act("Park", "제시하기", "therapy");
            if (explore)
            {
                Act("therapy", "대조하기", "sequence");
                Act("manifest", "대조하기", "sequence");
            }
            if (alternate)
            {
                Act("sequence", "대조하기", "charter");
                Act("sequence", "대조하기", "manifest");
            }
            else
            {
                Act("charter", "대조하기", "sequence");
                Act("vault", "진입하기");
            }
            Act("wash", "살펴보기");
            if (protectTeam)
            {
                Assert.That(game.GetTrigger("tracked"), Is.True);
                Act("signal", "읽기");
                Assert.That(game.OnDisk("systemHack"), Is.False);
                Mount("B02");
                var beforeEntry = game.Capture();
                var module = game.ImportLibraryFile("systemHack", "전환기");
                var relay = game.ImportLibraryFile("relayImage", "중계본");
                Assert.That(game.RunLibraryProgram(module, relay).Success, Is.True);
                Act("Sage", "체포하기");
                Assert.That(game.GetTrigger("thread.lost"), Is.True, "Entry before the feed switches is still visible.");
                game.Tick(4);
                Assert.That(game.GetTrigger("c05.feedHeld"), Is.False);
                Assert.That(game.IsDiscovered("heldFeed"), Is.False);

                game.Restore(beforeEntry);
                var index = game.ImportLibraryFile("boardIndex", "보관목록");
                var result = game.RunMountedProgram("systemHack", index, "회의철");
                Assert.That(result.Success, Is.True, result.Message);
                Assert.Throws<CommandException>(() => game.EjectDisk(false));
                Assert.That(game.IsDiscovered("boardFile"), Is.False);
                WaitForProgram();
                Assert.That(game.GetTrigger("c05.feedHeld"), Is.False);
                Assert.That(game.Data["회의철"].value.id, Is.EqualTo("boardFile"));
                Assert.That(game.IsDiscovered("boardTape"), Is.False);
                Act("boardFile", "읽기");
                Act("boardTape", "재생하기");
                Assert.That(game.ActiveRecording, Is.Not.Null);
                Act("boardPrint", "살펴보기");
                Assert.That(game.ActivePhoto.Image, Is.EqualTo("CasePhotos/FairNoon"));
                Assert.That(game.InspectPhoto(0.45f, 0.53f).Message, Does.Contain("46"));
                game.ActivePhoto.Flip();
                Assert.That(game.InspectPhoto(0.55f, 0.53f).Message, Does.Contain("64번"));
                game.ClosePhoto();
                game.Store("장부", game.Reference(game.Entity("boardLedger")));
                Assert.That(game.Execute("장부.대조하기(인수증)").Success, Is.True);
                WaitForFieldReport();
                Assert.That(game.IsDiscovered("boardReceipt"), Is.True);
                game.Free("보관목록");
                Analyze("systemHack", "relayImage", null, "heldFeed", 3);
                Assert.That(game.GetTrigger("c05.feedHeld"), Is.True);
                Assert.That(game.GetTrigger("injection.stopped"), Is.False);
                Act("wash", "살펴보기");
                Assert.That(game.GetTrigger(CodeCaseCompiler.ReportFlag("c05", "mirrorHeld")), Is.True);
            }
            string feed = protectTeam ? "heldFeed" : "signal";
            Reject("c05", 2, "baseline", "chorus", protectTeam ? "boardReceipt" : "network", "pledgeList", feed);
            TraceEarlierCases();
            Submit("c05", "baseline", "chorus", "linkedLedger", traceArchives ? "delegation" : "pledgeList", feed);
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
                    Assert.That(game.Threads.Count(t => t.State == AgentState.Disconnected), Is.EqualTo(protectTeam ? 0 : 1));
                    Assert.That(game.GetTrigger(CodeCaseCompiler.ReportFlag("c05", "blindEntry")), Is.EqualTo(protectTeam));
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
            if (explore) Act("wash", "살펴보기");
            Act("wash", "중단하기");
            string intervention = alternate ? "idle" : "scientist";
            string receipt = alternate ? "microfilm" : "book";
            Reject("c05", 2, "lock", intervention, receipt, "custody");
            if (!protectTeam)
            {
                // Recovery must remain possible with the feed off or the chair already detained.
                Act("signal", "읽기");
                Assert.That(game.GetTrigger("case.c05.response.readSaved"), Is.True);
                Analyze("systemHack", "boardIndex", null, "boardFile", 2);
                Act("boardFile", "읽기");
                Act("boardLedger", "대조하기", "h17");
            }
            if (explore) Act("boardReceipt", "대조하기", receipt);
            else Act(receipt, "대조하기", "boardReceipt");
            Submit("c05", "lock", intervention, alternate ? "sealedFilm" : "sealedBook", "custody");
            Reload();
            Assert.That(game.GetTrigger("end.washed"), Is.EqualTo(alternate));
            Assert.That(game.GetTrigger("end.center"), Is.Not.EqualTo(alternate));
            string ending = game.ReadMail(alternate ? "dispatch-05B" : "dispatch-05A").body;
            Assert.That(ending, Does.Contain(protectTeam ? "작전 통신원 전원 복귀" : highRisk ? "돌아오지 않았습니다" : alternate ? "의장 사망" : "전원의 인계"));
            Assert.That(ending.Contains("급여 봉투"), Is.EqualTo(traceArchives));
            Assert.That(game.Execute("Park.체포하기()").Success, Is.False);
            Assert.That(game.Execute("hq.사격요청(Park)").Success, Is.False);
            Visit(alternate ? "shortShift" : "newShift");
        }

        [Test]
        public void IsolatedPersonalRecordDoesNotInventThePlayersOath()
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            var personal = definition.ReadCaseDocuments().Single(document => document.id == "personal");
            game = ClinicScenario.Create();
            CodeCaseCompiler.Install(game, new[] { personal }, isolatedPreview: true);
            game.ReadMail(CodeCaseCompiler.EntryId(personal));
            Act("archiveK", "대조하기", "caseLog");
            Act("archiveK", "읽기");
            Submit("personal", "self", "mission", "caseLog");
            Act("appointmentLetter", "읽기");
            Assert.That(game.IsDiscovered("oathBlank"), Is.True);
            Assert.That(game.IsDiscovered("oathDeclined") || game.IsDiscovered("oathAccepted"), Is.False);
            Act("mission", "대조하기", "caseLog");
            Submit("personal", "prior", "oathBlank");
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
        public void TwoRoomsInCaseFiveReceiveThePairedSignalThreeMinutesApart()
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            var document = definition.ReadCaseDocuments().Single(d => d.id == "c05");
            var runtime = ClinicScenario.Create();
            foreach (string id in new[] { "wash", "imprint" })
            {
                var layout = document.objects.Single(o => o.id == id).map;
                // Deploy directly to compare the two authored channels on a shared clock.
                layout.entryMeters = 60;
                runtime.CreateInstance("Place", id, id);
                runtime.RegisterFieldRoom(id, document.id, layout);
            }
            runtime.MoveThread("thread01", "wash");
            runtime.MoveThread("thread02", "imprint");
            runtime.Tick(7);
            RecordingLine Switch(string id) => runtime.FieldAudio(id).Page().Lines.Single(l => l.Text.Contains("스위치"));
            var first = Switch("imprint");
            var second = Switch("wash");
            Assert.That(first.Peaks, Is.EqualTo(second.Peaks));
            Assert.That(second.Origin.Time - first.Origin.Time, Is.EqualTo(180).Within(0.001));
            Assert.That(first.Origin.RoomId, Is.Not.EqualTo(second.Origin.RoomId));
            runtime.SetTrigger(CodeCaseCompiler.ReportFlag(document.id, "stopWash"), true);
            runtime.Tick(6);
            Assert.That(runtime.FieldAudio("wash").Page().Lines.Any(l => l.Text.Contains("스위치")), Is.False);
            Assert.That(Switch("imprint").Origin.Time, Is.GreaterThan(second.Origin.Time));
        }

        // Test necessity as well as reachability. Remove one source from a private copy of the
        // graph. An alternate witness or another route to the same object must not bypass it.
        [TestCase("c01", "page2", "queueIndex", "run")]
        [TestCase("c01", "page2", "formReader", "run")]
        [TestCase("c01", "departure", "photo", "inspectPhoto")]
        [TestCase("c01", "bolt", "flatBit", "combine")]
        [TestCase("c01", "bolt", "punchClock", "examine")]
        [TestCase("c02", "page2", "waveComparator", "run")]
        [TestCase("c02", "stamp", "Mae", "present")]
        [TestCase("c02", "page3", "cover", "examine")]
        [TestCase("c03", "knowledge", "ridgeReader", "run")]
        [TestCase("c03", "knowledge", "waveComparator", "run")]
        [TestCase("c03", "page3", "Nora", "present")]
        [TestCase("supplement", "page1", "outbox", "examine")]
        [TestCase("c04", "page2", "dispatchBox", "examine")]
        [TestCase("c04", "capacity", "historyReader", "run")]
        [TestCase("c04", "recall", "telegramReader", "run")]
        [TestCase("c04", "recall", "Sol", "talk")]
        [TestCase("c05", "number", "lift", "examine")]
        [TestCase("c05", "page2", "ridgeReader", "run")]
        [TestCase("c05", "scope", "joinReader", "run")]
        [TestCase("c05", "page3", "systemHack", "run")]
        public void MissingInvestigationBlocksItsCheckpoint(string chapter, string page, string target, string action)
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            var original = definition.ReadCaseDocuments().Single(d => d.id == chapter);
            var document = CodeCaseAsset.Read(JsonUtility.ToJson(original));
            var checkpoint = document.nodes.Single(n => n.id == page);
            var operations = document.nodes.Where(n => n.kind == CaseNodeKind.Command && n.command.targetId == target &&
                n.command.templateKey.StartsWith(action + "(", System.StringComparison.Ordinal)).Select(n => n.id).ToArray();
            Assert.That(operations, Is.Not.Empty);
            string unchanged = JsonUtility.ToJson(document);
            var result = new CodeCaseBranchPlan(document, new KernelRuntime()).CheckWithoutActions(operations);
            var check = result.pages.Single(p => p.nodeId == page);
            Assert.That(check.before, Is.True);
            Assert.That(check.after, Is.False);
            Assert.That(check.blockers, Is.Not.Empty);
            Assert.That(JsonUtility.ToJson(document), Is.EqualTo(unchanged));
            // Keep the response's outgoing edges. Removing them would also lift the
            // prerequisite on actions that are only available after this response.
            Assert.That(document.links.RemoveAll(l => operations.Contains(l.from)), Is.Positive);
            var plan = new CodeCaseBranchPlan(document, new KernelRuntime());
            Assert.That(plan.ReportWarnings().Any(w => w.StartsWith("답안 " + checkpoint.reportOrder + " · " +
                checkpoint.DisplayName + " · ", System.StringComparison.Ordinal)), Is.True,
                chapter + " / " + page + " can still be completed without " + target + "." + action);
        }

        [TestCase("ClinicScenario", 32, 94)]
        [TestCase("TrialScenario", 21, 59)]
        public void EachGraphOpensAloneAndHasEvidenceRoutesForAllPages(string asset, int expectedPages, int expectedSlots)
        {
            var definition = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>($"Assets/1_Core/Operations/{asset}.asset");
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
            Assert.That(pages, Is.EqualTo(expectedPages));
            Assert.That(slots, Is.EqualTo(expectedSlots));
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
            Act("Maggie", "질문하기", "GlobalMindFair");
            Act("invite", "읽기");
            Reload();
            Submit("c01", "VictorHale", "terms", "hall");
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
