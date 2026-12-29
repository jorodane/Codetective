using System;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class LibraryMonitorPage
    {
        private Text diskLabel, processLabel;
        private RectTransform filesBar, scratchBar, progressBar;
        private Button import, process;

        private void BuildDisk()
        {
            diskLabel = MonitorWidgets.Label(transform, font, new Vector2(28, -407), new Vector2(230, 28), "", 19);
            var track = Panel("DiskCapacity", transform, new Vector2(28, -438), new Vector2(230, 9), MonitorWidgets.ButtonColor);
            filesBar = Panel("LocalFiles", track, Vector2.zero, Vector2.zero, new Color(0.42f, 0.76f, 0.52f));
            scratchBar = Panel("Scratch", track, Vector2.zero, Vector2.zero, new Color(0.92f, 0.72f, 0.34f));
            import = MonitorWidgets.Button(transform, font, new Vector2(28, -462), new Vector2(230, 46), "파일 가져오기", ChooseOriginal);
            process = MonitorWidgets.Button(transform, font, new Vector2(28, -520), new Vector2(230, 48), "", ShowProcess);
            processLabel = process.GetComponentInChildren<Text>();
            processLabel.fontSize = 19;
            progressBar = Panel("AnalysisProgress", process.transform, new Vector2(0, -44), Vector2.zero, MonitorWidgets.Foreground);
        }

        private void RefreshDisk()
        {
            const float unit = 230f / KernelRuntime.DiskCapacityKB;
            int used = runtime.DiskUsedKB, scratch = runtime.DiskScratchKB;
            diskLabel.text = $"디스크   {used} / {KernelRuntime.DiskCapacityKB} KB";
            filesBar.sizeDelta = new Vector2(unit * (used - scratch), 9);
            scratchBar.anchoredPosition = new Vector2(filesBar.sizeDelta.x, 0);
            scratchBar.sizeDelta = new Vector2(unit * scratch, 9);
            import.interactable = runtime.AvailableFiles.Any();
            RefreshProgress();
        }

        private void RefreshProgress()
        {
            var job = runtime.RunningProgram;
            bool hasReport = !string.IsNullOrEmpty(runtime.LastProgramReport);
            process.interactable = job != null || hasReport;
            if (job == null)
            {
                processLabel.text = hasReport ? "최근 분석 결과" : $"남은 공간   {runtime.DiskFreeKB} KB";
                progressBar.sizeDelta = Vector2.zero;
                return;
            }
            float fraction = Mathf.Clamp01((float)(1 - job.remainingMinutes / job.durationMinutes));
            progressBar.sizeDelta = new Vector2(fraction * 230, 4);
            processLabel.text = $"분석 {Mathf.FloorToInt(fraction * 100)}%   ·   중지";
        }

        private void ShowProcess()
        {
            if (!Browsing) return;
            var job = runtime.RunningProgram;
            if (job != null)
            {
                OpenDialog("분석을 중지할까요?", Shorten(runtime.AnalysisTitle(job), 590, 22) +
                    $"\n남은 시간 {job.remainingMinutes:0.#}분   ·   임시 공간 {runtime.DiskScratchKB} KB\n중지하면 진행 중인 분석 결과가 사라집니다.", false, false);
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
            OpenList("파일 가져오기", $"남은 공간 {runtime.DiskFreeKB} KB   ·   저장할 원본을 고르세요.");
            int row = 0;
            foreach (var file in runtime.AvailableFiles)
            {
                var button = ListButton(destinations, FolderPitch, () => NameCopy(file));
                Position(button, row++, FolderPitch, false);
                bool stored = runtime.OnDisk(file.Id);
                string type = file.Program ? "프로그램" : "파일";
                button.GetComponentInChildren<Text>().text = $"  {type}   " + Shorten(runtime.KnownName(file.Id), 256, 21) +
                    $"   {file.SizeKB} KB" + (stored ? "   저장됨" : "");
                button.interactable = !stored;
            }
            destinations.sizeDelta = new Vector2(592, Math.Max(270, row * FolderPitch));
        }

        private void NameCopy(LibraryFile file)
        {
            if (!Interactive || !dialog.gameObject.activeSelf || runtime.AvailableFile(file.Id) == null) return;
            int folder = ParentFolder;
            string extra = file.Program ? $"   ·   실행 시 임시 {file.ScratchKB} KB" : "";
            string description = runtime.KnownSummary(file.Id);
            string promptText = $"저장 {file.SizeKB} KB   /   남음 {runtime.DiskFreeKB} KB" + extra;
            if (!string.IsNullOrWhiteSpace(description)) promptText += "\n\n" + description;
            EditName(Shorten(runtime.KnownName(file.Id), 580, 28), promptText,
                runtime.SuggestedFileName(file.Id), name =>
                {
                    var stored = runtime.ImportLibraryFile(file.Id, name, folder);
                    search.SetTextWithoutNotify("");
                    selectedId = stored.id;
                    ResetDetail();
                    int index = runtime.LibraryVariables.Where(Matches).TakeWhile(s => s.id != selectedId).Count();
                    variableRows.anchoredPosition = new Vector2(0, Mathf.Max(0, (index + 1) * VariablePitch - ListHeight));
                    feedback.text = "자료실에 저장했습니다.";
                }, false);
        }

        private void ChooseInput(DataSlot program)
        {
            var file = runtime.AvailableFile(program.value.id);
            if (file == null || runtime.RunningProgram != null) return;
            OpenList(Shorten(program.name, 396, 28) + "   /   입력 파일", $"임시 {file.ScratchKB} KB   ·   남음 {runtime.DiskFreeKB} KB   ·   항목을 눌러 실행", true);
            int row = 0;
            foreach (var choice in runtime.ProgramInputs(file.Id))
            {
                var button = ListButton(destinations, FolderPitch, () => Apply(() =>
                {
                    var answer = runtime.RunLibraryProgram(program, choice.file, nameInput.text, choice.reference);
                    if (!answer.Success) throw new CommandException(answer.Message);
                    feedback.text = "커널에서 분석 중입니다.";
                }));
                Position(button, row++, FolderPitch, false);
                string label = choice.reference == null ?
                    Shorten(choice.file.name + "   /   " + runtime.KnownName(choice.file.value.id), 370, 21) :
                    Shorten(choice.file.name, 168, 21) + "  +  " + Shorten(choice.reference.name, 168, 21);
                button.GetComponentInChildren<Text>().text = $"  {label}   ·   {choice.minutes:0.##}분   실행";
            }
            destinations.sizeDelta = new Vector2(592, Math.Max(198, row * FolderPitch));
            if (row == 0) error.text = "분석 가능한 조합이 없습니다. 입력 파일과 필요한 대조본을 자료실에 저장하세요.";
        }
    }
}
