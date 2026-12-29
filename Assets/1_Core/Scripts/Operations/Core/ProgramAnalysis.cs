using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    // Only IDs of authored case entities are scheduled. No file paths or executable code.
    [Serializable]
    public sealed class AnalysisJob
    {
        public string programId, fileId, referenceId, variantId;
        public bool HasReference => !string.IsNullOrEmpty(referenceId);
        public bool Uses(string id) => id == programId || id == fileId || HasReference && id == referenceId;
        internal string[] InputIds => HasReference ? new[] { fileId, referenceId } : new[] { fileId };
        public double durationMinutes, remainingMinutes;
        public int outputSlot;
        public int ramKB;
        public string step = "";
        public string[] fieldReports = Array.Empty<string>();
        public bool OccupiesConsole => ramKB > KernelRuntime.BackgroundRamKB;
        internal AnalysisJob Copy()
        {
            var copy = (AnalysisJob)MemberwiseClone();
            copy.fieldReports = fieldReports?.ToArray() ?? Array.Empty<string>();
            return copy;
        }
    }

    public sealed partial class KernelRuntime
    {
        // The console can give up its memory to one foreground job. Agents run in the field.
        public const int RamCapacityKB = 1024;
        public const int ConsoleRamKB = 256;
        public const int BackgroundRamKB = RamCapacityKB - ConsoleRamKB;
        private AnalysisJob analysis;
        public int ProgramRamKB => analysis?.ramKB ?? 0;
        public int RamUsedKB => ProgramRamKB + (analysis?.OccupiesConsole == true ? 0 : ConsoleRamKB);
        public int ProgramMinutesLeft => (int)Math.Ceiling(analysis?.remainingMinutes ?? 0);
        public int ProgramPercent => analysis == null ? 0 : (int)(100 * (1 - analysis.remainingMinutes / analysis.durationMinutes));
        public int PendingFieldReportCount => analysis?.fieldReports.Length ?? 0;
        // If a scripted conversation freezes the clock it must still be possible to advance it.
        public bool ConsoleOccupied => analysis?.OccupiesConsole == true && !TerminalConversationPausesWorld;
        public bool IsRunningProgram(string programId, string inputId = null) => analysis != null &&
            analysis.programId == programId && (string.IsNullOrEmpty(inputId) || analysis.fileId == inputId || analysis.referenceId == inputId);
        public string ConsoleBusyMessage => Language == CommandLocale.Korean ?
            "프로그램이 커널을 사용 중입니다. 자료실에서 진행 상황을 확인하거나 작업을 중지하세요." :
            "The program is using the console. Check progress or stop the job in the library.";

        private void RequireConsole()
        {
            if (string.IsNullOrEmpty(executingAgent) && ConsoleOccupied) throw new CommandException(ConsoleBusyMessage);
        }

        public int RequiredProgramRam(string programId, int workRamKB)
        {
            if (string.IsNullOrEmpty(programId) || !digitalFiles.TryGetValue(programId, out var file) || !file.Program)
                throw new CommandException("실행할 프로그램을 확인하세요.");
            if (workRamKB < 0 || workRamKB > RamCapacityKB - file.SizeKB)
                throw new CommandException($"프로그램 {file.SizeKB} KB와 작업 메모리 {workRamKB} KB를 확인하세요. RAM 한도 {RamCapacityKB} KB / {programId}");
            return file.SizeKB + workRamKB;
        }
        public AnalysisJob RunningProgram => analysis?.Copy();
        public string LastProgramReport { get; private set; } = "";

        private ActionResponseDefinition AnalysisResponse(Entity program, Operation operation, Datum[] arguments)
        {
            var call = new Invocation { Target = program, Arguments = arguments, Runtime = this };
            var response = operation.CaseBindings?.FirstOrDefault(b => b.Matches(call));
            if (response == null || response.argumentIds.Length != arguments.Length || string.IsNullOrEmpty(response.variantId))
                throw new CommandException("이 파일을 처리할 수 있는 프로그램이 아닙니다.");
            return response;
        }

        private static double AnalysisMinutes(Operation operation, ActionResponseDefinition response) =>
            response.workMinutes > 0 ? response.workMinutes : Math.Max(1, operation.Minutes);

        // The library picker uses the same operation permissions as completion and execution.
        public IEnumerable<(DataSlot file, DataSlot reference, double minutes, int ramKB, string step)> ProgramInputs(string programId)
        {
            if (analysis != null || IsDayEnded || AvailableFile(programId)?.Program != true || !OnDisk(programId)) yield break;
            var owner = Entity(programId);
            var stored = LibraryVariables.Where(s => s.localFile && AvailableFile(s.value.id)?.Program == false)
                .GroupBy(s => s.value.id).ToDictionary(g => g.Key, g => g.First());
            var shown = new HashSet<(string, string)>();
            // Enumerate authored calls, not the Cartesian product of files and aliases.
            foreach (var op in owner.EffectiveOperations.Where(o => o.IsProgramRun && o.CaseBindings != null && OperationDenial(owner, o, null) == null))
            {
                foreach (var response in ActiveCaseBindings(op))
                {
                    var ids = response.argumentIds;
                    if (ids.Length != op.Parameters.Length || !ids.All(stored.ContainsKey)) continue;
                    var call = new Invocation { Runtime = this, Target = owner, Arguments = ids.Select(id => stored[id].value).ToArray() };
                    string referenceId = ids.Length == 2 ? ids[1] : null;
                    if (!response.Matches(call) || !shown.Add((ids[0], referenceId))) continue;
                    yield return (stored[ids[0]], referenceId == null ? null : stored[referenceId], AnalysisMinutes(op, response),
                        RequiredProgramRam(programId, response.workRamKB), response.programStep);
                }
            }
        }

        public ExecutionResult RunLibraryProgram(DataSlot program, DataSlot file, string outputName = "", DataSlot reference = null)
            => RunProgram(program.value.id, program, file, outputName, reference);

        public ExecutionResult RunMountedProgram(string programId, DataSlot file, string outputName = "", DataSlot reference = null)
            => RunProgram(programId, null, file, outputName, reference);

        private ExecutionResult RunProgram(string programId, DataSlot shortcut, DataSlot file, string outputName, DataSlot reference)
        {
            DataSlot Current(DataSlot selected)
            {
                var current = LibraryVariable(selected.id);
                if (!current.localFile || current.value.id != selected.value.id)
                    throw new CommandException("선택한 파일이 바뀌었습니다. 다시 선택하세요.");
                return current;
            }
            if (AvailableFile(programId)?.Program != true || !OnDisk(programId))
                throw new CommandException("B 드라이브에 해당 프로그램 디스켓을 넣으세요.");
            string name = shortcut == null ? null : Current(shortcut).name;
            var inputs = reference == null ? new[] { Current(file) } : new[] { Current(file), Current(reference) };
            ValidateProgramInputs(programId, inputs.Select(s => s.value.id).ToArray());
            outputName = Normalize(outputName).Trim();
            if (outputName.Length > 0)
            {
                CheckName(outputName);
                if (data.ContainsKey(outputName)) throw new CommandException("이미 사용 중인 변수 이름입니다.");
            }
            string prefix = outputName.Length == 0 ? "" : outputName + " = ";
            string suffix =
                (Language == CommandLocale.Korean ? ".실행(" : ".run(") + string.Join(", ", inputs.Select(s => s.name)) + ")";
            var answer = ExecuteLinkedInput(prefix + (name ?? CommandObjectReference.Write(programId)) + suffix,
                prefix + (name ?? KnownName(programId)) + suffix);
            if (answer.Success && outputName.Length > 0) MoveLibraryVariable(data[outputName].id, inputs[0].folderId);
            return answer;
        }

        public string AnalysisTitle(AnalysisJob job) => KnownName(job.programId) + "  ·  " +
            (string.IsNullOrEmpty(job.step) ? "" : job.step + "  ·  ") + KnownName(job.fileId) +
            (job.HasReference ? " + " + KnownName(job.referenceId) : "");

        private Datum StartAnalysis(Entity program, Operation operation, Datum[] arguments)
        {
            bool ko = Language == CommandLocale.Korean;
            if (analysis != null) throw new CommandException(ko ? "다른 프로그램이 실행 중입니다." : "A program is already running.");
            ValidateProgramInputs(program.Id, arguments.Select(a => a.id).ToArray());
            var response = AnalysisResponse(program, operation, arguments);
            RequireDiskSpace(digitalFiles[program.Id].ScratchKB, ProgramFreeKB);
            int ram = RequiredProgramRam(program.Id, response.workRamKB);
            if (ram > BackgroundRamKB && TerminalConversationPausesWorld)
                throw new CommandException(ko ? "안내가 끝나면 이 작업을 시작할 수 있습니다." : "Finish the briefing before starting this job.");
            double minutes = AnalysisMinutes(operation, response);
            analysis = new AnalysisJob { programId = program.Id, fileId = arguments[0].id,
                referenceId = arguments.Length == 2 ? arguments[1].id : "", variantId = response.variantId,
                durationMinutes = minutes, remainingMinutes = minutes, ramKB = ram, step = response.programStep ?? "" };
            Revision++;
            Datum task = Datum.Ref(DataKind.Task, "kernel", "KERNEL  /  " + AnalysisTitle(analysis) +
                (ko ? $" 분석 중  ({minutes:0.##}분)" : $" running  ({minutes:0.##} min)") + $"   RAM {ram} KB" +
                (analysis.OccupiesConsole ? (ko ? "\n명령 입력 일시 중지 · 현장 보고는 작업 종료 후 표시됩니다." :
                    "\nConsole suspended. Field reports will appear when the job ends.") : ""));
            task.startsAnalysis = true;
            return task;
        }

        public void CancelProgram()
        {
            if (analysis != null) EndAnalysis(Language == CommandLocale.Korean ? "분석을 중지했습니다." : "Analysis stopped.");
        }

        private void TickAnalysis(double minutes)
        {
            if (analysis == null) return;
            analysis.remainingMinutes -= minutes;
            if (analysis.remainingMinutes > MinuteEpsilon) return;
            try
            {
                // Permissions or the selected response can change during a run. Never
                // deliver a different branch just because the scenario advanced.
                var program = Entity(analysis.programId);
                CheckEntityAccess(program);
                var files = analysis.InputIds.Select(Entity).ToArray();
                foreach (var file in files) CheckEntityAccess(file);
                Datum[] args = files.Select(Reference).ToArray();
                var op = ResolveOperation(program, "run", args, null);
                var response = AnalysisResponse(program, op, args);
                if (response.variantId != analysis.variantId) throw new CommandException("분석 조건이 변경됐습니다. 다시 실행하세요.");
                Datum value = Invoke(program, op, args, null, finishAnalysis: true);
                var text = value.authoredNarrative ? NarrativeText(value) : new ObjectReferenceText(Format(value));
                // A single discovered report is the useful return value, independent of its console caption.
                var report = response.discoveries.Length == 1 ? Entity(response.discoveries[0]) : null;
                Datum output = IsPlayerVisible(report) ? Reference(report) : value;
                EndAnalysis(text.ToSource(), output);
            }
            catch (CommandException error) { EndAnalysis(error.Message); }
        }

        private bool QueueFieldReport(string line)
        {
            if (analysis?.OccupiesConsole != true) return false;
            analysis.fieldReports = analysis.fieldReports.Append($"[{TimeOfDay(Minute)}] " + line).ToArray();
            Revision++;
            NarrativeUpdated();
            return true;
        }

        private void EndAnalysis(string message, Datum output = null)
        {
            var job = analysis;
            analysis = null;
            string title = "KERNEL  /  " + AnalysisTitle(job);
            string line = title + "\n" + message;
            var slot = data.Values.FirstOrDefault(s => s.id == job.outputSlot);
            if (slot != null && slot.value.kind == DataKind.Task && slot.value.id == "kernel")
            {
                if (output == null) Free(slot.name);
                else
                {
                    try
                    {
                        Store(slot.name, output);
                        line += "\n" + slot.name + " = " + Format(output);
                    }
                    catch (CommandException error)
                    {
                        Free(slot.name);
                        line += "\n" + error.Message;
                    }
                }
            }
            // Keep field and program messages separate so a failed analysis cannot strip links
            // from a field report that has already arrived.
            foreach (string report in job.fieldReports)
                RecordGeneral(new TerminalConsoleEntry { text = report, response = true, linked = true });
            LastProgramReport = ObjectReferenceText.PlainText(string.Join("\n\n", job.fieldReports.Append(line)));
            RecordGeneral(new TerminalConsoleEntry { text = line, response = true, linked = output != null });
            NarrativeUpdated();
        }

        private void RestoreDisk(KernelSnapshot snapshot)
        {
            LastProgramReport = snapshot.lastProgramReport ?? "";
            foreach (var slot in data.Values)
                if (slot.localFile && (slot.initialReference || !slot.value.CanReferenceEntity || !digitalFiles.ContainsKey(slot.value.id)))
                    throw new CommandException("저장된 파일 원본을 찾을 수 없습니다.");
            var pending = snapshot.analysis;
            // Unity's inline serializer can round-trip a null job as an empty instance.
            if (pending != null && string.IsNullOrEmpty(pending.programId) && string.IsNullOrEmpty(pending.fileId) &&
                !pending.HasReference && string.IsNullOrEmpty(pending.variantId) && pending.durationMinutes == 0 && pending.remainingMinutes == 0 && pending.outputSlot == 0)
                pending = null;
            if (pending != null)
            {
                if (string.IsNullOrEmpty(pending.programId) || string.IsNullOrEmpty(pending.fileId) || string.IsNullOrEmpty(pending.variantId) ||
                    !(pending.remainingMinutes > 0 && pending.remainingMinutes <= pending.durationMinutes && pending.durationMinutes < double.PositiveInfinity))
                    throw new CommandException("저장된 프로그램의 실행 정보가 올바르지 않습니다.");
                ValidateProgramInputs(pending.programId, pending.InputIds);
            }
            analysis = pending?.Copy();
            if (analysis != null)
            {
                // Pre-RAM saves have no working memory reservation.
                if (analysis.ramKB == 0) analysis.ramKB = digitalFiles[analysis.programId].SizeKB;
                if (analysis.ramKB < digitalFiles[analysis.programId].SizeKB || analysis.ramKB > RamCapacityKB ||
                    analysis.fieldReports.Any(string.IsNullOrEmpty))
                    throw new CommandException("저장된 프로그램의 메모리 또는 현장 보고를 확인하세요.");
            }
            // Older saves can have a running job in the pre-drive workspace. Finish that job in place.
            if (analysis != null && !OnDisk(analysis.programId) && (mountedA != "" || mountedB != ""))
                throw new CommandException("실행 중인 프로그램의 디스켓을 확인하세요.");
            if (DiskFreeKB < 0 || ProgramFreeKB < 0) throw new CommandException("저장 데이터가 디스크 용량을 초과했습니다.");
        }
    }
}
