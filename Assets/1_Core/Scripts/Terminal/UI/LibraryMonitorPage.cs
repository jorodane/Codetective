using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [DisallowMultipleComponent, RequireComponent(typeof(MonitorPage))]
    public sealed partial class LibraryMonitorPage : MonoBehaviour, IMonitorPageContent
    {
        private const int All = -1;
        private const int Root = 0;
        private const int ListHeight = 420, FolderHeight = 150;
        private const int FolderPitch = 50;
        private const int VariablePitch = 70;
        private KernelRuntime runtime;
        private MonitorPageHost host;
        private TerminalController terminal;
        private Font font;
        private RectTransform folderRows, variableRows;
        private Text heading, total, detail, feedback;
        private MonitorNoteInput search;
        private Button clearSearch, renameFolder, moveFolder, deleteFolder, insert, inspect, move, rename, remove;
        private Image photo;
        private DataViewerView viewer;
        private readonly Dictionary<int, Button> folders = new Dictionary<int, Button>();
        private readonly Dictionary<int, Button> variables = new Dictionary<int, Button>();
        private IReadOnlyList<DataSlot> slots;
        private IReadOnlyList<LibraryFolder> tree;
        private int folderId = All, selectedId, revision, profileRevision;
        private float nextRefresh;
        private bool Interactive => isActiveAndEnabled && host.CurrentPage == GetComponent<MonitorPage>() && terminal.InteractionEnabled;
        private bool Browsing => Interactive && !dialog.gameObject.activeSelf;
        private int ParentFolder => Math.Max(Root, folderId);

        public void Initialize(KernelRuntime value, Font typeface)
        {
            runtime = value; font = typeface;
            host = GetComponentInParent<MonitorPageHost>();
            terminal = host.GetComponent<TerminalController>();
            if (folderRows == null) Build();
            CloseDialog();
            folderId = All; selectedId = 0;
            search.SetTextWithoutNotify("");
            folderRows.anchoredPosition = variableRows.anchoredPosition = Vector2.zero;
            feedback.text = "";
            Refresh();
        }

        private void OnEnable() { if (runtime != null && folderRows != null) Refresh(); }
        private void OnDisable()
        {
            if (dialog == null) return;
            CloseDialog();
            feedback.text = "";
        }

        private void Update()
        {
            if (runtime == null || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.2f;
            if (revision != runtime.Revision || profileRevision != host.ProfilePageRevision) Refresh();
            else RefreshProgress();
        }

        private void Build()
        {
            MonitorWidgets.Rule(transform, 266, 90, 2, 592);
            MonitorWidgets.Rule(transform, 600, 90, 2, 592);
            ConsoleGlyph.Add(transform, ConsoleSymbol.Folder, new Vector2(28, -100), 24, ConsoleSurface.Mint);
            MonitorWidgets.Caption(transform, font, new Vector2(60, -90), new Vector2(72, 44), "폴더", 25, ConsoleSurface.Mint);
            MonitorWidgets.Button(transform, font, new Vector2(136, -90), new Vector2(122, 44), "+ 새 폴더", CreateFolder);
            folderRows = MonitorWidgets.ScrollList("LibraryFolders", "FolderRows", transform, new Vector2(28, -148), new Vector2(230, FolderHeight));
            BuildDisk();
            renameFolder = MonitorWidgets.Button(transform, font, new Vector2(28, -582), new Vector2(230, 44), "폴더 이름 변경", RenameFolder);
            moveFolder = MonitorWidgets.Button(transform, font, new Vector2(28, -638), new Vector2(110, 44), "이동", MoveFolder);
            deleteFolder = MonitorWidgets.Button(transform, font, new Vector2(148, -638), new Vector2(110, 44), "삭제", DeleteFolder);

            search = SingleLine(transform, new Vector2(276, -90), new Vector2(316, 44), "변수 이름 · 자료형 검색");
            ConsoleGlyph.Add(search.transform, ConsoleSymbol.Search, new Vector2(12, -12), 20, ConsoleSurface.Muted);
            foreach (var field in new[] { search.textComponent.rectTransform, search.placeholder.rectTransform })
            {
                field.anchoredPosition += new Vector2(30, 0);
                field.sizeDelta -= new Vector2(30, 0);
            }
            clearSearch = MonitorWidgets.Button(transform, font, new Vector2(512, -90), new Vector2(80, 44), "지우기", () =>
            {
                if (Browsing) search.text = "";
            });
            clearSearch.name = "ClearLibrarySearch";
            clearSearch.GetComponentInChildren<Text>(true).fontSize = 19;
            search.onValueChanged.AddListener(_ =>
            {
                variableRows.anchoredPosition = Vector2.zero;
                feedback.text = "";
                if (revision == runtime.Revision) ShowVariables(); else Refresh();
            });
            variableRows = MonitorWidgets.ScrollList("LibraryVariables", "VariableRows", transform, new Vector2(276, -148), new Vector2(316, ListHeight));
            total = MonitorWidgets.Label(transform, font, new Vector2(276, -588), new Vector2(316, 34), "", 22);
            feedback = MonitorWidgets.Label(transform, font, new Vector2(276, -626), new Vector2(316, 60), "", 20);

            heading = MonitorWidgets.Label(transform, font, new Vector2(610, -92), new Vector2(266, 42), "", 28);
            heading.alignment = TextAnchor.MiddleLeft;
            heading.color = ConsoleSurface.Mint;
            feedback.color = ConsoleSurface.Amber;
            ConsoleTypography.Fit(feedback, 16);
            detail = MonitorWidgets.ScrollText(transform, font, new Vector2(610, -148), new Vector2(482, ListHeight));
            detail.fontSize = 23;
            photo = MonitorWidgets.Rect("LibraryPhoto", transform, new Vector2(610, -148), new Vector2(136, 170)).gameObject.AddComponent<Image>();
            photo.preserveAspect = true; photo.raycastTarget = false; photo.gameObject.AddComponent<CrtMeshEffect>();
            viewer = gameObject.AddComponent<DataViewerView>(); viewer.Initialize(detail, photo, host.DataPhotoFor);
            insert = MonitorWidgets.Button(transform, font, new Vector2(610, -582), new Vector2(236, 44), "명령창에 넣기", InsertVariable);
            inspect = MonitorWidgets.Button(transform, font, new Vector2(856, -582), new Vector2(236, 44), "사진 살펴보기", InspectMedia);
            move = MonitorWidgets.Button(transform, font, new Vector2(610, -638), new Vector2(154, 44), "변수 이동", MoveVariable);
            rename = MonitorWidgets.Button(transform, font, new Vector2(774, -638), new Vector2(154, 44), "이름 변경", RenameVariable);
            remove = MonitorWidgets.Button(transform, font, new Vector2(938, -638), new Vector2(154, 44), "변수 삭제", DeleteVariable);
            deleteFolder.image.color = remove.image.color = ConsoleSurface.Caution;
            insert.image.color = MonitorWidgets.SelectedButtonColor;
            ConsoleTypography.Fit(inspect.GetComponentInChildren<Text>(true), 17);
            BuildDialog();
        }

        private MonitorNoteInput SingleLine(Transform parent, Vector2 at, Vector2 size, string hint)
        {
            MonitorNoteInput input = MonitorWidgets.Input(parent, font, at, size);
            input.lineType = InputField.LineType.SingleLine;
            input.textComponent.fontSize = 22;
            Text label = MonitorWidgets.Label(input.transform, font, new Vector2(12, -8), size - new Vector2(24, 16), hint, 21);
            label.color = ConsoleSurface.Muted; input.placeholder = label;
            return input;
        }

        private void Refresh()
        {
            if (workingDisk != runtime.MountedId(false))
            {
                workingDisk = runtime.MountedId(false);
                folderId = All;
                selectedId = 0;
                folderRows.anchoredPosition = variableRows.anchoredPosition = Vector2.zero;
                search.SetTextWithoutNotify("");
                ResetDetail();
            }
            revision = runtime.Revision;
            profileRevision = host.ProfilePageRevision;
            tree = runtime.LibraryFolders;
            slots = runtime.LibraryVariables;
            if (folderId > Root && !tree.Any(f => f.id == folderId)) folderId = All;
            ShowFolders();
            RefreshDisk();
            ShowVariables();
        }

        private string FolderPath(int id)
        {
            if (id <= Root) return id == All ? "전체" : "미분류";
            var parts = new Stack<string>();
            while (id > Root)
            {
                LibraryFolder folder = tree.First(f => f.id == id);
                parts.Push(folder.name);
                id = folder.parentId;
            }
            return string.Join(" / ", parts);
        }

        private IEnumerable<(LibraryFolder folder, int depth)> FolderTree()
        {
            var children = tree.ToLookup(f => f.parentId);
            var stack = new Stack<(LibraryFolder folder, int depth)>();
            foreach (LibraryFolder root in children[Root].Reverse()) stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                yield return item;
                foreach (LibraryFolder child in children[item.folder.id].Reverse()) stack.Push((child, item.depth + 1));
            }
        }

        private void ShowFolders()
        {
            int row = 0;
            var counts = slots.ToLookup(s => s.folderId);
            void Add(int id, string label, int depth, int count)
            {
                if (!folders.TryGetValue(id, out Button button))
                {
                    button = folders[id] = ListButton(folderRows, FolderPitch, () => SelectFolder(id));
                    MonitorWidgets.Label(button.transform, font, new Vector2(182, -4), new Vector2(40, 36), "", 18).alignment = TextAnchor.MiddleRight;
                }
                Position(button, row++, FolderPitch, id == folderId);
                Text title = button.transform.GetChild(0).GetComponent<Text>();
                float indent = Mathf.Min(56, depth * 14);
                title.rectTransform.anchoredPosition = new Vector2(10 + indent, -4);
                title.rectTransform.sizeDelta = new Vector2(166 - indent, 36);
                title.text = Shorten((depth > 0 ? "> " : "") + label, 166 - indent, 21);
                button.transform.GetChild(1).GetComponent<Text>().text = count.ToString();
            }
            Add(All, "전체", 0, slots.Count);
            Add(Root, "미분류", 0, counts[Root].Count());
            foreach (var item in FolderTree()) Add(item.folder.id, item.folder.name, item.depth, counts[item.folder.id].Count());
            RemoveMissing(folders, tree.Select(f => f.id).Append(All).Append(Root));
            folderRows.sizeDelta = new Vector2(230, Math.Max(FolderHeight, row * FolderPitch));
            renameFolder.interactable = deleteFolder.interactable = folderId > Root;
            moveFolder.interactable = folderId > Root && tree.Count > 1;
        }

        private Button ListButton(RectTransform rows, int pitch, Action click)
        {
            Button button = MonitorWidgets.Button(rows, font, Vector2.zero, new Vector2(rows.sizeDelta.x, pitch - 6), "", click);
            Text text = button.GetComponentInChildren<Text>(true);
            text.alignment = TextAnchor.MiddleLeft; text.fontSize = 21;
            return button;
        }

        private static void Position(Button button, int row, int pitch, bool selected)
        {
            ((RectTransform)button.transform).anchoredPosition = new Vector2(0, -row * pitch);
            button.image.color = selected ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
        }

        private static void RemoveMissing(Dictionary<int, Button> buttons, IEnumerable<int> ids)
        {
            foreach (int id in buttons.Keys.Except(ids).ToArray())
            {
                GameObject target = buttons[id].gameObject;
                buttons.Remove(id); target.SetActive(false);
                if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
            }
        }

        private void SelectFolder(int id)
        {
            if (!Browsing) return;
            folderId = id;
            variableRows.anchoredPosition = Vector2.zero;
            feedback.text = "";
            Refresh();
        }

        private bool Matches(DataSlot slot)
        {
            if (folderId != All && slot.folderId != folderId) return false;
            string query = search.text.Trim();
            return query.Length == 0 || slot.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                runtime.TypeName(slot.value).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ShowVariables()
        {
            bool hasQuery = search.text.Length > 0;
            clearSearch.gameObject.SetActive(hasQuery);
            // The clear action sits outside the field to avoid swallowing IME
            // selection clicks. Keep the full placeholder when search is empty.
            float inputWidth = hasQuery ? 228 : 316;
            ((RectTransform)search.transform).sizeDelta = new Vector2(inputWidth, 44);
            search.textComponent.rectTransform.sizeDelta = new Vector2(inputWidth - 54, 28);
            DataSlot[] shown = slots.Where(Matches).ToArray();
            var job = runtime.RunningProgram;
            int previous = selectedId;
            if (!shown.Any(s => s.id == selectedId)) selectedId = shown.FirstOrDefault()?.id ?? 0;
            if (selectedId != previous) ResetDetail();
            RemoveMissing(variables, shown.Select(s => s.id));
            for (int i = 0; i < shown.Length; i++)
            {
                DataSlot slot = shown[i];
                int id = slot.id;
                if (!variables.TryGetValue(id, out Button button))
                {
                    button = variables[id] = ListButton(variableRows, VariablePitch, () => SelectVariable(id));
                    button.gameObject.AddComponent<LibraryVariableDrag>().Initialize(this, id);
                    Text title = button.GetComponentInChildren<Text>(true);
                    title.rectTransform.anchoredPosition = new Vector2(12, -4); title.rectTransform.sizeDelta = new Vector2(292, 30);
                    MonitorWidgets.Label(button.transform, font, new Vector2(12, -35), new Vector2(292, 26), "", 18).color = new Color(0.54f, 0.77f, 0.61f);
                }
                Position(button, i, VariablePitch, id == selectedId);
                string type = slot.pendingCombination ? "조합 중" : job?.outputSlot == slot.id ? "분석 중" : runtime.TypeName(slot.value);
                if (slot.localFile && runtime.AvailableFile(slot.value.id) is LibraryFile file) type += $"   {file.SizeKB} KB";
                button.transform.GetChild(0).GetComponent<Text>().text = Shorten(slot.name, 292, 21);
                button.transform.GetChild(1).GetComponent<Text>().text = Shorten(type + "   /   " + FolderPath(slot.folderId), 292, 18);
            }
            variableRows.sizeDelta = new Vector2(316, Math.Max(ListHeight, shown.Length * VariablePitch));
            total.text = Shorten(FolderPath(folderId), 190, 22) + "  ·  " + shown.Length + "개";
            ShowDetail(shown.FirstOrDefault(s => s.id == selectedId));
        }

        private void SelectVariable(int id)
        {
            if (!Browsing) return;
            if (revision != runtime.Revision) Refresh();
            if (!variables.ContainsKey(id)) return;
            if (selectedId != id)
            {
                ResetDetail();
                SignalSweep.Run(variables[id].transform, .15f);
            }
            selectedId = id;
            feedback.text = "";
            foreach (var row in variables) row.Value.image.color = row.Key == id ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            ShowDetail(slots.FirstOrDefault(s => s.id == id));
        }

        private void ResetDetail()
        {
            detail.rectTransform.anchoredPosition = Vector2.zero;
            detail.transform.parent.GetComponent<ScrollRect>().StopMovement();
        }

        private void ShowDetail(DataSlot slot)
        {
            heading.text = slot == null ? Shorten(FolderPath(folderId), 266, 28) : Shorten(slot.name, 266, 28);
            Datum value = slot?.value;
            string id = value?.CanReferenceEntity == true ? value.id : null;
            bool recording = runtime.CanReviewRecording(id);
            bool examine = runtime.CanExamine(id);
            var file = slot?.localFile == true ? runtime.AvailableFile(id) : null;
            bool program = file?.Program == true;
            bool media = recording || examine || program;
            if (slot == null)
                viewer.Clear(slots.Count == 0 ? "저장한 변수가 없습니다.\n\n커널에서 이름을 붙여 저장한 값이 이곳에 표시됩니다." :
                    search.text.Trim().Length > 0 ? "검색 결과가 없습니다.\n\n검색어를 지우거나 다른 폴더에서 찾아보세요." :
                    "이 폴더에 담긴 변수가 없습니다.\n\n전체에서 변수를 선택한 뒤 이 폴더로 끌어오세요.");
            else
            {
                string info = (runtime.MountedDisk(false)?.Code ?? "커널 메모리") + "   /   " + FolderPath(slot.folderId);
                if (file != null)
                    info += program ? $"\nB{file.ProgramDisk:00}   프로그램 {file.SizeKB} KB   /   임시 {file.ScratchKB} KB" :
                        $"\n디지털 파일   {file.SizeKB} KB   /   원본 사본";
                else if (runtime.RunningProgram?.outputSlot == slot.id) info += "\n분석이 끝나면 이 이름으로 결과가 저장됩니다.";
                string location = runtime.FieldLocation(id);
                if (!string.IsNullOrEmpty(location)) info += "\n" + location;
                if (heading.text != slot.name) info = slot.name + "\n" + info;
                if (!string.IsNullOrEmpty(id))
                {
                    string[] others = slots.Where(s => s.id != slot.id && s.value.CanReferenceEntity && s.value.id == id).Select(s => s.name).ToArray();
                    if (others.Length > 0) info += "\n같은 대상의 다른 변수  " + string.Join(", ", others);
                }
                if (id != null && runtime.CanLinkObject(id))
                {
                    var model = runtime.CurrentInformation.View(id);
                    media |= value.kind == DataKind.Photo && !string.IsNullOrEmpty(model.PhotoId) || runtime.IsMapped(id);
                    viewer.Show(model, info, media || !string.IsNullOrEmpty(model.PhotoId) ? null : host.EvidencePhotoFor(id));
                    if (media) photo.enabled = false;
                }
                else viewer.Clear((slot.pendingCombination ? "조합 중" : runtime.TypeName(value)) + "\n" + info + "\n\n" + runtime.Format(value));
            }
            RectTransform viewport = (RectTransform)detail.transform.parent;
            viewport.anchoredPosition = new Vector2(photo.enabled ? 760 : 610, -148);
            viewport.sizeDelta = new Vector2(photo.enabled ? 332 : 482, ListHeight);
            inspect.GetComponentInChildren<Text>(true).text = program ? runtime.OnDisk(id) ? "프로그램 실행" : $"B{file.ProgramDisk:00} 넣기" : runtime.IsMapped(id) ? "지도에서 보기" : recording ? "녹취 확인" : examine ? "조사하기" : "사진 살펴보기";
            inspect.gameObject.SetActive(media);
            inspect.interactable = !runtime.ConsoleOccupied && (!program || runtime.RunningProgram == null && !runtime.IsDayEnded);
            ((RectTransform)insert.transform).sizeDelta = new Vector2(media ? 236 : 482, 44);
            copy.interactable = slot != null && !slot.pendingCombination && value.kind != DataKind.Task && value.kind != DataKind.Empty;
            insert.interactable = slot != null && !runtime.ConsoleOccupied;
            rename.interactable = slot != null;
            remove.interactable = slot != null && !runtime.ConsoleOccupied && runtime.CanUseTerminalKeyword("free");
            move.interactable = slot != null && tree.Count > 0;
        }

        private void InsertVariable()
        {
            if (!Browsing) return;
            DataSlot selected = runtime.LibraryVariables.FirstOrDefault(s => s.id == selectedId);
            if (selected != null) terminal.TryInsertVariableName(selected.name);
        }

        private void InspectMedia()
        {
            if (!Browsing) return;
            DataSlot selected = runtime.LibraryVariables.FirstOrDefault(s => s.id == selectedId);
            if (selected == null || !selected.value.CanReferenceEntity) return;
            if (selected.localFile && runtime.AvailableFile(selected.value.id)?.Program == true)
            {
                if (runtime.OnDisk(selected.value.id)) ChooseInput(selected.value.id, selected);
                else ChooseDisk(true);
                return;
            }
            if (runtime.IsMapped(selected.value.id))
            {
                if (host.TryNavigate("map")) host.CurrentPage.GetComponent<FieldMapMonitorPage>().FocusRoom(selected.value.id);
                return;
            }
            bool recording = runtime.CanReviewRecording(selected.value.id);
            bool examine = runtime.CanExamine(selected.value.id);
            if (!examine && !recording && selected.value.kind != DataKind.Photo) return;
            string command = selected.name + (recording ? ".play()" : examine ? ".examine()" : ".inspectPhoto()");
            string display = runtime.Language == CommandLocale.Korean ? selected.name +
                (recording ? ".재생하기()" : examine ? ".조사하기()" : ".살펴보기()") : command;
            var result = runtime.ExecuteLinkedInput(command, display);
            if (result.Success) host.ShowPage("kernel");
            else feedback.text = result.Message;
        }

        private string Shorten(string value, float width, int size)
        {
            var settings = heading.GetGenerationSettings(Vector2.zero);
            settings.fontSize = size;
            settings.horizontalOverflow = HorizontalWrapMode.Overflow;
            float Measure(string text) => heading.cachedTextGeneratorForLayout.GetPreferredWidth(text, settings) / heading.pixelsPerUnit;
            if (Measure(value) <= width) return value;
            int low = 0, high = value.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (Measure(value.Substring(0, mid) + "..") <= width) low = mid;
                else high = mid - 1;
            }
            return value.Substring(0, low) + "..";
        }
    }
}
