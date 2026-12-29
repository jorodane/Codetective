using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    // Only IDs of authored case entities are scheduled. No file paths or executable code.
    [Serializable]
    public sealed class AnalysisJob
    {
        public string programId, fileId, variantId;
        public double durationMinutes, remainingMinutes;
        public int outputSlot;
        internal AnalysisJob Copy() => (AnalysisJob)MemberwiseClone();
    }

    public sealed partial class KernelRuntime
    {
        private AnalysisJob analysis;
        public AnalysisJob RunningProgram => analysis?.Copy();
        public string LastProgramReport { get; private set; } = "";

        private ActionResponseDefinition AnalysisResponse(Entity program, Operation operation, Datum[] arguments)
        {
            var call = new Invocation { Target = program, Arguments = arguments, Runtime = this };
            var response = operation.CaseBindings?.FirstOrDefault(b => b.Matches(call));
            if (response == null || response.argumentIds.Length != 1 || string.IsNullOrEmpty(response.variantId))
                throw new CommandException("이 파일을 처리할 수 있는 프로그램이 아닙니다.");
            return response;
        }

        private static double AnalysisMinutes(Operation operation, ActionResponseDefinition response) =>
            response.workMinutes > 0 ? response.workMinutes : Math.Max(1, operation.Minutes);

        // The library picker uses the same operation permissions as completion and execution.
        public IEnumerable<(DataSlot file, double minutes)> ProgramInputs(string programId)
        {
            if (IsDayEnded || AvailableFile(programId)?.Program != true || !OnDisk(programId)) yield break;
            var owner = Entity(programId);
            var operation = owner.EffectiveOperations.FirstOrDefault(o => o.IsProgramRun && OperationDenial(owner, o, null) == null);
            if (operation == null) yield break;
            foreach (var slot in LibraryVariables.Where(s => s.localFile && AvailableFile(s.value.id)?.Program == false)
                .GroupBy(s => s.value.id).Select(group => group.First()))
            {
                var call = new Invocation { Runtime = this, Target = owner, Arguments = new[] { slot.value } };
                var response = ActiveCaseBindings(operation).FirstOrDefault(b => b.Matches(call));
                if (response != null) yield return (slot, AnalysisMinutes(operation, response));
            }
        }

        public ExecutionResult RunLibraryProgram(DataSlot program, DataSlot file, string outputName = "")
        {
            DataSlot currentProgram = LibraryVariable(program.id), currentFile = LibraryVariable(file.id);
            if (!currentProgram.localFile || !currentFile.localFile || currentProgram.value.id != program.value.id ||
                currentFile.value.id != file.value.id)
                throw new CommandException("선택한 파일이 바뀌었습니다. 다시 선택하세요.");
            ValidateProgramPair(currentProgram.value.id, currentFile.value.id);
            outputName = Normalize(outputName).Trim();
            if (outputName.Length > 0)
            {
                CheckName(outputName);
                if (data.ContainsKey(outputName)) throw new CommandException("이미 사용 중인 변수 이름입니다.");
            }
            string source = (outputName.Length == 0 ? "" : outputName + " = ") + currentProgram.name +
                (Language == CommandLocale.Korean ? ".실행(" : ".run(") + currentFile.name + ")";
            var answer = ExecuteLinkedInput(source, source);
            if (answer.Success && outputName.Length > 0) MoveLibraryVariable(data[outputName].id, currentFile.folderId);
            return answer;
        }

        private Datum StartAnalysis(Entity program, Operation operation, Datum[] arguments)
        {
            bool ko = Language == CommandLocale.Korean;
            if (analysis != null) throw new CommandException(ko ? "다른 프로그램이 실행 중입니다." : "A program is already running.");
            string id = arguments[0].id;
            ValidateProgramPair(program.Id, id);
            var response = AnalysisResponse(program, operation, arguments);
            RequireDiskSpace(digitalFiles[program.Id].ScratchKB, DiskFreeKB);
            double minutes = AnalysisMinutes(operation, response);
            analysis = new AnalysisJob { programId = program.Id, fileId = id, variantId = response.variantId,
                durationMinutes = minutes, remainingMinutes = minutes };
            Revision++;
            Datum task = Datum.Ref(DataKind.Task, "kernel", "KERNEL  /  " + KnownName(program.Id) + "  ·  " + KnownName(id) +
                (ko ? $" 분석 중  ({minutes:0.##}분)" : $" running  ({minutes:0.##} min)"));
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
                var file = Entity(analysis.fileId);
                CheckEntityAccess(program);
                CheckEntityAccess(file);
                Datum[] args = { Reference(file) };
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

        private void EndAnalysis(string message, Datum output = null)
        {
            var job = analysis;
            analysis = null;
            string title = "KERNEL  /  " + KnownName(job.programId) + "  ·  " + KnownName(job.fileId);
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
            LastProgramReport = ObjectReferenceText.PlainText(line);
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
                string.IsNullOrEmpty(pending.variantId) && pending.durationMinutes == 0 && pending.remainingMinutes == 0 && pending.outputSlot == 0)
                pending = null;
            if (pending != null)
            {
                if (string.IsNullOrEmpty(pending.programId) || string.IsNullOrEmpty(pending.fileId) || string.IsNullOrEmpty(pending.variantId) ||
                    !(pending.remainingMinutes > 0 && pending.remainingMinutes <= pending.durationMinutes && pending.durationMinutes < double.PositiveInfinity))
                    throw new CommandException("저장된 프로그램의 실행 정보가 올바르지 않습니다.");
                ValidateProgramPair(pending.programId, pending.fileId);
            }
            analysis = pending?.Copy();
            if (DiskFreeKB < 0) throw new CommandException("저장 데이터가 디스크 용량을 초과했습니다.");
        }
    }
}
