using Codetective.Presentation;
using System;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class LibraryMonitorPage
    {
        private Text diskLabel, programLabel, processLabel;
        private RectTransform filesBar, programBar, scratchBar, progressBar;
        private Button import, process, driveA, driveB, copy, paste;
        private string workingDisk, displayedA, displayedB;
        private int displayedPercent = -1;

        private void BuildDisk()
        {
            copy = MonitorWidgets.Button(transform, font, new Vector2(882, -90), new Vector2(88, 44), "복사", CopyVariable);
            paste = MonitorWidgets.Button(transform, font, new Vector2(980, -90), new Vector2(112, 44), "붙여넣기", PasteVariable);
            Button Drive(int y, bool program, out Text label, out RectTransform bar)
            {
                var button = MonitorWidgets.Button(transform, font, new Vector2(28, -y), new Vector2(230, 60),
                    program ? "DriveB" : "DriveA", () => ChooseDisk(program));
                label = button.GetComponentInChildren<Text>(true);
                label.fontSize = 19;
                var track = Panel("Capacity", button.transform, new Vector2(0, -59), new Vector2(230, 6), MonitorWidgets.ButtonColor);
                bar = Panel("Files", track, Vector2.zero, Vector2.zero, new Color(0.42f, 0.76f, 0.52f));
                return button;
            }
            driveA = Drive(309, false, out diskLabel, out filesBar);
            driveB = Drive(385, true, out programLabel, out programBar);
            scratchBar = Panel("Scratch", programBar.parent, Vector2.zero, Vector2.zero, new Color(0.92f, 0.72f, 0.34f));
            import = MonitorWidgets.Button(transform, font, new Vector2(28, -462), new Vector2(230, 46), "파일 가져오기", ChooseOriginal);
            process = MonitorWidgets.Button(transform, font, new Vector2(28, -520), new Vector2(230, 48), "", ShowProcess);
            processLabel = process.GetComponentInChildren<Text>();
            processLabel.fontSize = 17;
            ConsoleTypography.Fit(processLabel, 14);
            progressBar = Panel("AnalysisProgress", process.transform, new Vector2(0, -44), Vector2.zero, MonitorWidgets.Foreground);
        }

        private void RefreshDisk()
        {
            string Status(bool program, int kb, int capacity)
            {
                var mounted = runtime.MountedDisk(program);
                if (mounted != null) return Shorten(mounted.Label, 214, 19) + $"\n{kb} / {capacity} KB";
                int count = runtime.Floppies.Count(d => d.program == program);
                string drive = program ? "B   3.5인치" : "A   5.25인치";
                return drive + (count > 0 ? $"\n디스켓 넣기  ({count})" : "\n비어 있음");
            }
            int scratch = runtime.DiskScratchKB, programs = runtime.ProgramUsedKB;
            if (displayedA != runtime.MountedId(false)) SignalSweep.Run(driveA.transform, .26f, true);
            if (displayedB != runtime.MountedId(true)) SignalSweep.Run(driveB.transform, .26f, true);
            displayedA = runtime.MountedId(false);
            displayedB = runtime.MountedId(true);
            diskLabel.text = Status(false, runtime.DiskUsedKB, KernelRuntime.DiskCapacityKB);
            programLabel.text = Status(true, programs, KernelRuntime.ProgramCapacityKB);
            float fraction = runtime.MountedId(false) == "" ? 0 : (float)runtime.DiskUsedKB / KernelRuntime.DiskCapacityKB;
            filesBar.sizeDelta = new Vector2(230f * Mathf.Clamp01(fraction), 6);
            programBar.sizeDelta = new Vector2(230f * (programs - scratch) / KernelRuntime.ProgramCapacityKB, 6);
            scratchBar.anchoredPosition = new Vector2(programBar.sizeDelta.x, 0);
            scratchBar.sizeDelta = new Vector2(230f * scratch / KernelRuntime.ProgramCapacityKB, 6);
            driveA.image.color = runtime.MountedId(false) == "" ? MonitorWidgets.ButtonColor : MonitorWidgets.SelectedButtonColor;
            driveB.image.color = runtime.MountedId(true) == "" ? MonitorWidgets.ButtonColor : MonitorWidgets.SelectedButtonColor;
            import.interactable = !runtime.ConsoleOccupied && runtime.AvailableFiles.Any();
            paste.interactable = !runtime.ConsoleOccupied && runtime.CopiedVariable.Length > 0;
            RefreshProgress();
        }

        private void CopyVariable()
        {
            if (!Browsing) return;
            try
            {
                runtime.CopyLibraryVariable(selectedId);
                feedback.text = Shorten(runtime.CopiedVariable, 178, 20) + " 복사됨";
                Refresh();
            }
            catch (CommandException failure) { feedback.text = failure.Message; }
        }

        private void PasteVariable()
        {
            if (!Browsing || runtime.CopiedVariable.Length == 0) return;
            int folder = ParentFolder;
            EditName("자료 붙여넣기", "저장 위치   " + Shorten(runtime.MountedDisk(false)?.Label ?? "커널 메모리", 418, 22),
                runtime.CopiedVariable, name =>
                {
                    selectedId = runtime.PasteLibraryVariable(name, folder);
                    search.SetTextWithoutNotify("");
                    ResetDetail();
                    RevealVariable();
                }, false);
        }

        private void RevealVariable()
        {
            int index = runtime.LibraryVariables.Where(Matches).TakeWhile(s => s.id != selectedId).Count();
            variableRows.anchoredPosition = new Vector2(0, Mathf.Max(0, (index + 1) * VariablePitch - ListHeight));
        }

        private void ChooseDisk(bool program)
        {
            if (!Browsing) return;
            var mounted = runtime.MountedDisk(program);
            var disks = runtime.Floppies.Where(d => d.program == program).ToArray();
            string message = mounted != null ? Shorten(mounted.Label, 575, 22) :
                disks.Length > 0 ? "사용할 디스켓을 고르세요." : program ? "프로그램을 받으면 이곳에 표시됩니다." : "사건 메일과 함께 디스켓이 도착합니다.";
            OpenList(program ? "B   /   3.5인치 프로그램" : "A   /   5.25인치 사건 자료", message);
            int row = 0;
            void Option(string label, Action click, bool enabled, bool selected = false)
            {
                var button = ListButton(destinations, FolderPitch, click);
                Position(button, row++, FolderPitch, selected);
                button.GetComponentInChildren<Text>().text = "  " + label;
                button.interactable = enabled;
            }
            if (program && mounted != null)
                foreach (var file in runtime.MountedPrograms)
                    Option("실행    " + Shorten(runtime.KnownName(file.Id), 320, 21) + $"    {file.SizeKB} KB",
                        () => ChooseInput(file.Id), runtime.RunningProgram == null && !runtime.IsDayEnded, true);
            bool canSwap = runtime.CanSwapDisk(program);
            if (mounted != null)
            {
                Option("라벨 쓰기", () =>
                {
                    EditName(mounted.Code + "   /   라벨 쓰기", "디스켓에 적을 제목을 입력하세요.", mounted.title,
                        name => runtime.LabelDisk(mounted.id, name), false);
                    nameInput.characterLimit = KernelRuntime.DiskTitleLimit;
                }, true);
                Option("꺼내기    " + Shorten(mounted.Label, 420, 21), () => Apply(() => runtime.EjectDisk(program)), canSwap);
            }
            foreach (var disk in disks.Where(d => d.id != mounted?.id))
                Option("넣기    " + Shorten(disk.Label, 466, 21), () => Apply(() => runtime.InsertDisk(disk.id)), canSwap);
            if (!canSwap) error.text = "작업이 끝나면 디스켓을 교체할 수 있습니다.";
            destinations.sizeDelta = new Vector2(592, Math.Max(270, row * FolderPitch));
        }

        private void RefreshProgress()
        {
            bool running = runtime.ProgramRamKB > 0;
            bool hasReport = !string.IsNullOrEmpty(runtime.LastProgramReport);
            process.interactable = running || hasReport;
            string status = running ? $"{runtime.ProgramPercent}%   ·   남은 {runtime.ProgramMinutesLeft}분   ·   중지" :
                hasReport ? "최근 분석 결과" : runtime.MountedId(false) == "" ? "커널 메모리 사용 중" : $"A 남음   {runtime.DiskFreeKB} KB";
            processLabel.text = status + $"\nRAM  {runtime.RamUsedKB} / {KernelRuntime.RamCapacityKB} KB";
            processLabel.color = running ? ConsoleSurface.Amber : MonitorWidgets.Foreground;
            if (displayedPercent == runtime.ProgramPercent) return;
            float start = progressBar.sizeDelta.x, target = runtime.ProgramPercent * 2.3f;
            bool advance = displayedPercent >= 0 && target > start;
            displayedPercent = runtime.ProgramPercent;
            MotionCue.Play(progressBar, advance ? .2f : 0, t =>
            {
                if (progressBar == null) return;
                progressBar.sizeDelta = new Vector2(Mathf.Lerp(target, start,
                    (1 - PresentationMotion.Ease(t)) * PresentationMotion.Strength), 4);
            });
            if (running && advance) SignalSweep.Run(process.transform, .24f, false, true);
        }

        private void ShowProcess()
        {
            if (!Browsing) return;
            var job = runtime.RunningProgram;
            if (job != null)
            {
                OpenDialog("분석을 중지할까요?", Shorten(runtime.AnalysisTitle(job), 590, 22) +
                    $"\n남은 시간 {job.remainingMinutes:0.#}분   ·   임시 공간 {runtime.DiskScratchKB} KB" +
                    "\n중지하면 분석 진행도를 잃습니다." + (runtime.PendingFieldReportCount > 0 ? $" 현장 보고 {runtime.PendingFieldReportCount}건은 유지됩니다." : ""), false, false);
                confirm.GetComponentInChildren<Text>().text = "중지";
                edit = _ => runtime.CancelProgram();
                return;
            }
            if (string.IsNullOrEmpty(runtime.LastProgramReport)) return;
            OpenList("최근 분석 결과", "커널에서도 결과와 연결된 단서를 확인할 수 있습니다.");
            cancel.GetComponentInChildren<Text>().text = "닫기";
            var report = MonitorWidgets.Label(destinations, font, new Vector2(8, -8), new Vector2(570, 0),
                runtime.LastProgramReport, 22);
            report.verticalOverflow = VerticalWrapMode.Overflow;
            float height = Mathf.Max(270, report.preferredHeight + 22);
            report.rectTransform.sizeDelta = new Vector2(570, height - 10);
            destinations.sizeDelta = new Vector2(592, height);
        }

        private void OpenList(string title, string message, bool output = false)
        {
            edit = null;
            OpenDialog(title, message, true, output);
            MonitorWidgets.ClearRows(destinations);
            destinations.anchoredPosition = Vector2.zero;
            if (!output) return;
            nameInput.characterLimit = 0;
            nameInput.SetTextWithoutNotify("");
        }

        private void ChooseOriginal()
        {
            if (!Browsing) return;
            ShowSources(false);
        }

        private void ShowSources(bool allCases)
        {
            OpenList("파일 가져오기", runtime.HasWorkingDisk ? $"A 남음 {runtime.DiskFreeKB} KB   ·   저장할 원본을 고르세요." :
                "디지털 파일을 저장하려면 A 디스켓을 넣으세요.");
            int row = 0;
            if (runtime.MountedId(false) != "")
            {
                var scope = ListButton(destinations, FolderPitch, () => ShowSources(!allCases));
                scope.GetComponentInChildren<Text>().text = allCases ? "  이 사건만 보기" : "  전체 사건 보기";
                Position(scope, row++, FolderPitch, true);
            }
            foreach (var file in runtime.LibrarySources(allCases))
            {
                var button = ListButton(destinations, FolderPitch, () => NameCopy(file));
                Position(button, row++, FolderPitch, false);
                bool stored = file.Program ? slots.Any(s => s.localFile && s.value.id == file.Id) : runtime.OnDisk(file.Id);
                string type = file.Program ? $"B{file.ProgramDisk:00} 별칭" : "A 파일";
                button.GetComponentInChildren<Text>().text = $"  {type}   " + Shorten(runtime.KnownName(file.Id), 256, 21) +
                    (file.Program ? "" : $"   {file.SizeKB} KB") + (stored ? "   저장됨" : "");
                button.interactable = !stored && (file.Program || runtime.HasWorkingDisk);
            }
            destinations.sizeDelta = new Vector2(592, Math.Max(270, row * FolderPitch));
        }

        private void NameCopy(LibraryFile file)
        {
            if (!Interactive || !dialog.gameObject.activeSelf || runtime.AvailableFile(file.Id) == null) return;
            int folder = ParentFolder;
            string description = runtime.KnownSummary(file.Id);
            string promptText = file.Program ? $"B{file.ProgramDisk:00}에 있는 프로그램의 별칭을 만듭니다." :
                $"A   저장 {file.SizeKB} KB   /   남음 {runtime.DiskFreeKB} KB";
            if (!string.IsNullOrWhiteSpace(description)) promptText += "\n\n" + description;
            EditName(Shorten(runtime.KnownName(file.Id), 580, 28), promptText,
                runtime.SuggestedFileName(file.Id), name =>
                {
                    var stored = runtime.ImportLibraryFile(file.Id, name, folder);
                    search.SetTextWithoutNotify("");
                    selectedId = stored.id;
                    ResetDetail();
                    RevealVariable();
                    feedback.text = "자료실에 저장했습니다.";
                }, false);
        }

        private void ChooseInput(string programId, DataSlot program = null)
        {
            var file = runtime.AvailableFile(programId);
            if (file == null || runtime.RunningProgram != null) return;
            OpenList(Shorten(program?.name ?? runtime.KnownName(programId), 396, 28) + "   /   입력 파일",
                $"B 임시 {file.ScratchKB} KB   ·   남음 {runtime.ProgramFreeKB} KB   ·   항목을 눌러 실행", true);
            const int pitch = 80;
            int row = 0;
            foreach (var choice in runtime.ProgramInputs(file.Id))
            {
                var button = ListButton(destinations, pitch, () => Apply(() =>
                {
                    var answer = program == null ? runtime.RunMountedProgram(programId, choice.file, nameInput.text, choice.reference)
                        : runtime.RunLibraryProgram(program, choice.file, nameInput.text, choice.reference);
                    if (!answer.Success) throw new CommandException(answer.Message);
                    feedback.text = runtime.ConsoleOccupied ? "작업이 끝나면 현장 보고도\n최근 분석 결과에 표시됩니다." : "분석을 시작했습니다.";
                }));
                Position(button, row++, pitch, false);
                string stage = string.IsNullOrEmpty(choice.step) ? "" : Shorten(choice.step, 164, 21) + "  ·  ";
                string label = choice.reference == null ?
                    Shorten(choice.file.name + "   /   " + runtime.KnownName(choice.file.value.id), 330, 21) :
                    Shorten(choice.file.name, 145, 21) + "  +  " + Shorten(choice.reference.name, 145, 21);
                string mode = choice.ramKB > KernelRuntime.BackgroundRamKB ? "명령 입력 일시 중지" : "명령 입력 가능";
                button.GetComponentInChildren<Text>().text = $"  {stage}{label}\n  {choice.minutes:0.##}분   ·   RAM {choice.ramKB} KB   ·   {mode}";
            }
            destinations.sizeDelta = new Vector2(592, Math.Max(198, row * pitch));
            if (row == 0) error.text = "분석 가능한 조합이 없습니다. 입력 파일과 필요한 대조본을 자료실에 저장하세요.";
        }
    }
}
