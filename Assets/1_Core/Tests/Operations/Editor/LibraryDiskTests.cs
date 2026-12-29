using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class LibraryDiskTests
    {
        private static KernelRuntime World(int extraRamKB = 0)
        {
            var r = ClinicScenario.Create();
            r.Language = CommandLocale.Korean;
            var program = r.CreateInstance("Program", "reader", "행 복원기");
            r.CreateInstance("DigitalFile", "queue", "접수대 인쇄 사본");
            r.CreateInstance("DigitalFile", "blank", "미사용 사본");
            r.CreateInstance("Document", "sheet", "복원표", false);
            r.RegisterLibraryFile("reader", 320, 384);
            r.RegisterLibraryFile("queue", 640);
            r.RegisterLibraryFile("blank", 560);
            Assert.That(r.MountedDisk(true), Is.Null);
            r.InsertDisk(r.Floppies.Single().id);
            program.AddCaseFunction(new OperationDefinition { Code = "run", Overrides = true,
                CaseNodeId = "demo.analysis", CaseArgumentsOnly = true, ReturnKind = DataKind.Any,
                Parameters = new[] { new OperationInput { Name = "file", SchemaId = "DigitalFile" } },
                Responses = new[] { new ActionResponseDefinition { variantId = "restore", workMinutes = 3,
                    workRamKB = extraRamKB, programStep = "행 추적",
                    condition = new StoryCondition { triggersOff = new[] { "expired" } },
                    argumentIds = new[] { "queue" }, discoveries = new[] { "sheet" },
                    result = Datum.Text("047  [[sheet|복원표]]"),
                    onReport = new StoryEffects { triggers = new[] { new TriggerValue { id = "finished", value = true } } } } }
            }, "run(Any:DigitalFile)");
            return r;
        }

        [TestCase(448, false)]
        [TestCase(449, true)]
        [TestCase(704, true)]
        public void ConsoleCanStayResidentOnlyWhenItsMemoryFits(int extra, bool occupied)
        {
            var r = World(extra);
            Assert.That(r.RamUsedKB, Is.EqualTo(KernelRuntime.ConsoleRamKB));
            var file = r.ImportLibraryFile("queue", "사본");
            var choice = r.ProgramInputs("reader").Single();
            Assert.That(choice.ramKB, Is.EqualTo(320 + extra));
            Assert.That(choice.step, Is.EqualTo("행 추적"));
            Assert.That(r.RunMountedProgram("reader", file).Success, Is.True);
            Assert.That(r.ConsoleOccupied, Is.EqualTo(occupied));
            Assert.That(r.RamUsedKB, Is.EqualTo(choice.ramKB + (occupied ? 0 : KernelRuntime.ConsoleRamKB)));
            Assert.That(r.IsRunningProgram("reader", "queue"), Is.True);
            Assert.That(r.IsRunningProgram("reader", "blank"), Is.False);
            Assert.That(r.Execute("메모 = 3").Success, Is.EqualTo(!occupied));
            Assert.That(r.Data.ContainsKey("메모"), Is.EqualTo(!occupied));
            r.Tick(3);
            Assert.That(r.IsRunningProgram("reader"), Is.False);
            Assert.That(r.RamUsedKB, Is.EqualTo(KernelRuntime.ConsoleRamKB));
            Assert.That(r.Execute("메모 = 4").Success, Is.True);
        }

        [Test]
        public void OversizeJobCannotAllocateMemoryOrCreateAnOutput()
        {
            var r = World(705);
            var file = r.ImportLibraryFile("queue", "사본");
            var result = r.RunMountedProgram("reader", file, "원문");
            Assert.That(result.Success, Is.False);
            Assert.That(result.Message, Does.Contain("RAM"));
            Assert.That(r.Data.ContainsKey("원문"), Is.False);
            Assert.That(r.ProgramRamKB, Is.Zero);
            Assert.That(r.DiskScratchKB, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FieldReportsSurviveAResumeAndAreReleasedExactlyOnceOnExit(bool cancel)
        {
            var r = World(576);
            var file = r.ImportLibraryFile("queue", "사본");
            r.SaveProtocol("protocol lookup() { return 91247; }");
            r.StartProtocol("thread01", "lookup", System.Array.Empty<Datum>());
            Assert.That(r.RunMountedProgram("reader", file, "원문").Success, Is.True);
            Assert.Throws<CommandException>(() => r.StartProtocol("thread02", "lookup", System.Array.Empty<Datum>()));
            Assert.That(r.Complete("사").Any(), Is.False);
            r.Tick(1.5);
            Assert.That(r.ProgramPercent, Is.EqualTo(50));
            Assert.That(r.PendingFieldReportCount, Is.EqualTo(1));
            Assert.That(r.TerminalConsoleTranscript().Text, Does.Not.Contain("91247"));
            var snapshot = r.Capture();
            r = World(576);
            r.Restore(snapshot);
            snapshot.analysis.fieldReports[0] = "changed";
            Assert.That(r.RunningProgram.fieldReports[0], Does.Contain("91247"));
            Assert.That(r.ProgramRamKB, Is.EqualTo(896));
            Assert.That(r.ConsoleOccupied, Is.True);
            if (cancel) r.CancelProgram();
            r.Tick(2);
            Assert.That(r.PendingFieldReportCount, Is.Zero);
            Assert.That(r.ConsoleOccupied, Is.False);
            Assert.That(r.LastProgramReport, Does.Contain("91247"));
            Assert.That(r.GetTrigger("finished"), Is.EqualTo(!cancel));
            Assert.That(r.Data.ContainsKey("원문"), Is.EqualTo(!cancel));
            var transcript = r.TerminalConsoleTranscript().Text;
            Assert.That(transcript.IndexOf("91247"), Is.GreaterThanOrEqualTo(0));
            Assert.That(transcript.LastIndexOf("91247"), Is.EqualTo(transcript.IndexOf("91247")));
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
            Assert.That(r.OnDisk("reader"), Is.True);
            Assert.That(r.DiskFreeKB, Is.EqualTo(140));
            Assert.That(r.ProgramUsedKB, Is.EqualTo(320));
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
            Assert.That(r.DiskFreeKB, Is.Zero);
            r.EjectDisk(true);
            Assert.That(r.ProgramInputs("reader"), Is.Empty);
            Assert.That(r.Execute("결과 = 복원.실행(사본)").Success, Is.False);
            Assert.That(r.Data.ContainsKey("결과"), Is.False);
            r.InsertDisk(r.Floppies.Single().id);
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
            Assert.That(r.DiskUsedKB, Is.EqualTo(640));
            Assert.That(r.ProgramUsedKB, Is.EqualTo(704));
            Assert.Throws<CommandException>(() => r.EjectDisk(true));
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
        public void ProgramMediaRequireFullDiscoveryAndExplicitInsertionEvenWhenTheShortcutExists()
        {
            var r = World();
            var disk = r.MountedDisk(true);
            r.LabelDisk(disk.id, "출력 기록");
            r.CreateInstance("Program", "second", "문서 조사", false);
            r.RegisterLibraryFile("second", 640, 320, 2);
            r.RegisterMail(new StoryMail { id = "mention", subject = "소식", body = "[[second|새 프로그램]]" });
            r.ReadMail("mention");
            Assert.That(r.Floppies.Count(), Is.EqualTo(1));
            r.Discover("second");
            var other = r.Floppies.Single(d => d.number == 2);
            Assert.That(r.MountedDisk(true).id, Is.EqualTo(disk.id));
            r.ImportLibraryFile("reader", "도구");
            var file = r.ImportLibraryFile("queue", "파일");
            r.InsertDisk(other.id);
            Assert.That(r.DiskUsedKB, Is.EqualTo(640));
            Assert.That(r.ProgramUsedKB, Is.EqualTo(640));
            Assert.That(r.ProgramInputs("reader"), Is.Empty);
            Assert.Throws<CommandException>(() => r.RunMountedProgram("reader", file));
            r.EjectDisk(true);
            r.Restore(r.Capture());
            Assert.That(r.ProgramUsedKB, Is.Zero);
            Assert.That(r.Execute("도구.실행(파일)").Success, Is.False);
            r.InsertDisk(disk.id);
            Assert.That(r.MountedDisk(true).title, Is.EqualTo("출력 기록"));
            Assert.That(r.RunMountedProgram("reader", file).Success, Is.True);
            Assert.Throws<CommandException>(() => r.InsertDisk(other.id));
            r.Tick(3);
            Assert.That(r.IsDiscovered("sheet"), Is.True);
        }

        private static KernelRuntime ComparisonWorld()
        {
            var runtime = World();
            runtime.CreateInstance("DigitalFile", "proof", "보관본");
            runtime.RegisterLibraryFile("proof", 96);
            runtime.CreateInstance("Document", "overlap", "대조표", false);
            runtime.Entity("reader").AddCaseFunction(new OperationDefinition { Code = "run", Overrides = true,
                CaseNodeId = "demo.compare", CaseArgumentsOnly = true, ReturnKind = DataKind.Any,
                Parameters = new[] { new OperationInput { Name = "file", SchemaId = "DigitalFile" },
                    new OperationInput { Name = "reference", SchemaId = "DigitalFile" } },
                Responses = new[] { new ActionResponseDefinition { variantId = "compare", workMinutes = 4,
                    argumentIds = new[] { "queue", "proof" }, discoveries = new[] { "overlap" },
                    result = Datum.Text("[[overlap|대조표]]") } }
            }, "run(Any:DigitalFile,Any:DigitalFile)");
            return runtime;
        }

        [Test]
        public void ComparisonUsesTwoDifferentCopiesAndTheAuthoredArgumentOrder()
        {
            var r = ComparisonWorld();
            var tool = r.ImportLibraryFile("reader", "판독기");
            var input = r.ImportLibraryFile("queue", "사본");
            r.Execute("별명 = 사본");
            Assert.That(r.ProgramInputs("reader").Single().reference, Is.Null);
            Assert.That(r.Execute("판독기.실행(사본, 별명)").Success, Is.False);
            Assert.That(r.Complete("판독기.실행(사본, ").Any(), Is.False);
            Assert.Throws<CommandException>(() => r.ValidateProgramInputs("reader", "queue", "queue"));
            Assert.DoesNotThrow(() => r.ValidateProgramInputs("reader", "queue", "blank"));
            var proof = r.ImportLibraryFile("proof", "보관본");
            Assert.That(r.ProgramInputs("reader").Count(), Is.EqualTo(2));
            var choice = r.ProgramInputs("reader").Single(c => c.reference != null);
            Assert.That(choice.reference.id, Is.EqualTo(proof.id));
            Assert.That(choice.minutes, Is.EqualTo(4));
            Assert.That(r.Complete("판독기.실행(사본, ").Select(c => c.Replacement), Does.Contain("판독기.실행(사본, 보관본"));
            Assert.That(r.Execute("판독기.실행(보관본, 사본)").Success, Is.False);
            r.Execute("보관본 = 0");
            Assert.Throws<CommandException>(() => r.RunLibraryProgram(tool, input, "결과", choice.reference));
            Assert.That(r.RunningProgram, Is.Null);
            r.Execute("보관본 = proof");
            Assert.That(r.Execute("결과 = 판독기.실행(사본, 보관본)").Success, Is.True);
            r.Tick(4);
            Assert.That(r.Data["결과"].value.id, Is.EqualTo("overlap"));
            Assert.That(r.IsCompletedCommand("판독기.실행(사본, 보관본)"), Is.True);
            Assert.That(r.IsCompletedCommand("판독기.실행(사본)"), Is.False);
        }

        [Test]
        public void PairedJobPinsBothFilesAcrossReloadAndReleasesThemOnCompletion()
        {
            var r = ComparisonWorld();
            var tool = r.ImportLibraryFile("reader", "판독기");
            var input = r.ImportLibraryFile("queue", "사본");
            var proof = r.ImportLibraryFile("proof", "보관본");
            Assert.That(r.RunLibraryProgram(tool, input, "결과", proof).Success, Is.True);
            r.Tick(1);
            r.Free("보관본");
            r.Free("사본");
            r.Free("판독기");
            var snapshot = r.Capture();
            r = ComparisonWorld();
            r.Restore(snapshot);
            Assert.That(r.RunningProgram.referenceId, Is.EqualTo("proof"));
            Assert.That(r.DiskFreeKB, Is.EqualTo(464));
            Assert.That(r.ProgramUsedKB, Is.EqualTo(704));
            Assert.Throws<CommandException>(() => r.ImportLibraryFile("blank", "다른사본"));
            Assert.That(r.IsDiscovered("overlap"), Is.False);
            r.Tick(3);
            Assert.That(r.DiskUsedKB, Is.Zero);
            Assert.That(r.Data["결과"].value.id, Is.EqualTo("overlap"));
            Assert.That(r.LastProgramReport, Does.Contain("보관본").And.Contain("대조표"));
            snapshot.analysis.referenceId = "queue";
            Assert.Throws<CommandException>(() => r.Restore(snapshot));
        }

        [Test]
        public void RejectsImpossibleAssignmentsAndInvalidSavedDurations()
        {
            var r = World();
            r.CreateInstance("DigitalFile", "tooBig", "기록");
            r.RegisterLibraryFile("tooBig", 800);
            Assert.Throws<CommandException>(() => r.ValidateProgramInputs("reader", "tooBig", "queue"));
            r.CreateInstance("Program", "large", "다른 도구");
            Assert.Throws<CommandException>(() => r.RegisterLibraryFile("large", 737, 10));
            r.RegisterLibraryFile("large", 737, 10, 2);
            Assert.That(r.MountedDisk(true).number, Is.EqualTo(1));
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
