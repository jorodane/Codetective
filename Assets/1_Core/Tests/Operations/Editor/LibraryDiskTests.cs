using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class LibraryDiskTests
    {
        private static KernelRuntime World()
        {
            var r = ClinicScenario.Create();
            r.Language = CommandLocale.Korean;
            var program = r.CreateInstance("Program", "reader", "행 복원기");
            r.CreateInstance("DigitalFile", "queue", "접수대 인쇄 사본");
            r.CreateInstance("DigitalFile", "blank", "미사용 사본");
            r.CreateInstance("Document", "sheet", "복원표", false);
            r.RegisterLibraryFile("reader", 320, 384);
            r.RegisterLibraryFile("queue", 640);
            r.RegisterLibraryFile("blank", 480);
            program.AddCaseFunction(new OperationDefinition { Code = "run", Overrides = true,
                CaseNodeId = "demo.analysis", CaseArgumentsOnly = true, ReturnKind = DataKind.Any,
                Parameters = new[] { new OperationInput { Name = "file", SchemaId = "DigitalFile" } },
                Responses = new[] { new ActionResponseDefinition { variantId = "restore", workMinutes = 3,
                    condition = new StoryCondition { triggersOff = new[] { "expired" } },
                    argumentIds = new[] { "queue" }, discoveries = new[] { "sheet" },
                    result = Datum.Text("047  [[sheet|복원표]]"),
                    onReport = new StoryEffects { triggers = new[] { new TriggerValue { id = "finished", value = true } } } } }
            }, "run(Any:DigitalFile)");
            return r;
        }

        [Test]
        public void DiskCountsDistinctCopiesAcrossFoldersAndRejectsAnOverflowBeforeChangingTheSlot()
        {
            var r = World();
            int folder = r.CreateLibraryFolder("대조");
            var first = r.ImportLibraryFile("queue", "사본", folder);
            Assert.That(r.Execute("인쇄 = 사본").Success, Is.True);
            r.RenameLibraryVariable(first.id, "저장본");
            r.ImportLibraryFile("blank", "공백");
            r.ImportLibraryFile("reader", "도구");
            Assert.That(r.DiskFreeKB, Is.Zero);
            Assert.That(r.Execute("메모 = 314").Success, Is.True);
            Assert.That(r.Execute("다른이름 = 도구").Success, Is.True);
            r.StoreInitialReference("기본", r.Reference(r.Entity("reader")));
            r.CreateInstance("DigitalFile", "extra", "기타");
            r.RegisterLibraryFile("extra", 500);
            Assert.That(r.Execute("추가 = extra").Success, Is.False);
            Assert.That(r.Data.ContainsKey("추가"), Is.False);
            Assert.That(r.Execute("저장본 = extra").Success, Is.False);
            Assert.That(r.Data["저장본"].value.id, Is.EqualTo("queue"));
            Assert.That(r.Data["저장본"].folderId, Is.EqualTo(folder));
            r.DeleteLibraryVariable(r.Data["인쇄"].id);
            Assert.That(r.DiskFreeKB, Is.Zero);
            Assert.That(r.Execute("저장본 = extra").Success, Is.True);
            Assert.That(r.DiskFreeKB, Is.EqualTo(140));
            r.Free("도구"); r.Free("다른이름");
            Assert.That(r.OnDisk("reader"), Is.False);
            Assert.That(r.DiskFreeKB, Is.EqualTo(460));
            Assert.That(r.AvailableFile("reader"), Is.Not.Null);
        }

        [Test]
        public void AReferenceInMailDoesNotRevealFileSizeOrAuthorizeAccess()
        {
            var r = World();
            r.CreateInstance("DigitalFile", "missing", "원본", false);
            r.RegisterLibraryFile("missing", 1024);
            r.RegisterMail(new StoryMail { id = "tip", subject = "제보", body = "[[missing|파일]]" });
            r.ReadMail("tip");
            Assert.That(r.IsIdentityOnly("missing"), Is.True);
            Assert.That(r.AvailableFile("missing"), Is.Null);
            Assert.Throws<CommandException>(() => r.ImportLibraryFile("missing", "비밀"));
            Assert.That(r.Execute("실마리 = missing").Success, Is.True);
            Assert.That(r.DiskUsedKB, Is.Zero);
            r.Discover("missing");
            Assert.That(r.DiskUsedKB, Is.Zero);
            r.ImportLibraryFile("missing", "파일");
            r.Free("파일");
            Assert.That(r.DiskUsedKB, Is.EqualTo(1024));
            r.Free("실마리");
            Assert.That(r.DiskUsedKB, Is.Zero);
        }

        [Test]
        public void OnlySavedAndAuthorizedInputsCanRunAndTheCheckAppearsAfterCompletion()
        {
            var r = World();
            Assert.That(r.Execute("reader.run(queue)").Success, Is.False);
            Assert.That(r.Execute("복원 = reader").Success, Is.True);
            Assert.That(r.Execute("복원.실행(queue)").Success, Is.False);
            var other = r.ImportLibraryFile("blank", "다른파일");
            Assert.That(r.ProgramInputs("reader"), Is.Empty);
            Assert.That(r.Execute("복원.실행(다른파일)").Success, Is.False);
            var file = r.ImportLibraryFile("queue", "사본");
            var suggestions = r.Complete("복원.실행(", linkObjects: true).Select(c => c.Replacement).ToArray();
            Assert.That(suggestions, Does.Contain("복원.실행(사본"));
            Assert.That(suggestions, Does.Not.Contain("복원.실행(다른파일"));
            Assert.That(r.Execute("결과 = 복원.실행(사본)").Success, Is.False);
            Assert.That(r.Data.ContainsKey("결과"), Is.False);
            r.DeleteLibraryVariable(other.id);
            Assert.Throws<CommandException>(() => r.DispatchAction("thread01", r.Entity("reader"), "run", file.value));
            Assert.That(r.Execute("결과 = 복원.실행(사본)").Success, Is.True);
            Assert.That(r.IsCompletedCommand("복원.실행(사본)"), Is.False);
            r.RenameLibraryVariable(r.Data["결과"].id, "기록");
            r.Tick(2.9);
            Assert.That(r.GetTrigger("finished"), Is.False);
            r.Tick(0.2);
            Assert.That(r.GetTrigger("finished"), Is.True);
            Assert.That(r.IsCompletedCommand("복원.실행(사본)"), Is.True);
            Assert.That(r.Data["기록"].value.id, Is.EqualTo("sheet"));
            Assert.That(r.RunningProgram, Is.Null);
        }

        [Test]
        public void ARunningJobRetainsItsInputsButNeverOverwritesAReusedOutputName()
        {
            var r = World();
            int folder = r.CreateLibraryFolder("인쇄기");
            var tool = r.ImportLibraryFile("reader", "복원");
            var copy = r.ImportLibraryFile("queue", "원본", folder);
            Assert.That(r.RunLibraryProgram(tool, copy, "결과").Success, Is.True);
            Assert.That(r.Data["결과"].folderId, Is.EqualTo(folder));
            r.Free("원본");
            r.Execute("복원 = 1");
            r.Execute("결과 = 2");
            Assert.That(r.DiskUsedKB, Is.EqualTo(1344));
            r.Tick(3.1);
            Assert.That(r.Data["결과"].value.number, Is.EqualTo(2));
            Assert.That(r.DiskUsedKB, Is.Zero);
            Assert.That(r.GetTrigger("finished"), Is.True);
            Assert.That(r.IsDiscovered("sheet"), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancellationAndChangedConditionsGiveNoEarlyReportAndReleaseScratch(bool cancel)
        {
            var r = World();
            var tool = r.ImportLibraryFile("reader", "분석기");
            var file = r.ImportLibraryFile("queue", "원본");
            Assert.That(r.RunLibraryProgram(tool, file, "기록").Success, Is.True);
            r.Tick(1);
            if (cancel) r.CancelProgram();
            else r.SetTrigger("expired", true);
            r.Tick(4);
            Assert.That(r.DiskScratchKB, Is.Zero);
            Assert.That(r.RunningProgram, Is.Null);
            Assert.That(r.Data.ContainsKey("기록"), Is.False);
            Assert.That(r.IsDiscovered("sheet"), Is.False);
            Assert.That(r.GetTrigger("finished"), Is.False);
            Assert.That(r.LastProgramReport, Does.Not.Contain("047"));
            Assert.That(r.Data["원본"].value.id, Is.EqualTo("queue"));
        }

        [Test]
        public void RejectsImpossibleAssignmentsAndInvalidSavedDurations()
        {
            var r = World();
            r.CreateInstance("DigitalFile", "tooBig", "기록");
            r.RegisterLibraryFile("tooBig", 800);
            Assert.Throws<CommandException>(() => r.ValidateProgramPair("reader", "tooBig"));
            Assert.Throws<CommandException>(() => r.RegisterLibraryFile("sheet", 10));
            var saved = r.Capture();
            r.Restore(saved);
            Assert.That(r.RunningProgram, Is.Null);
            saved.analysis = new AnalysisJob();
            r.Restore(saved);
            Assert.That(r.RunningProgram, Is.Null);
            saved.analysis = new AnalysisJob { programId = "reader", fileId = "queue", variantId = "restore",
                remainingMinutes = double.NaN, durationMinutes = 3 };
            Assert.Throws<CommandException>(() => r.Restore(saved));
        }
    }
}
