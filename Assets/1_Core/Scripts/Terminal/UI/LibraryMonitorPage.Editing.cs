using System;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class LibraryMonitorPage
    {
        private RectTransform dialog, card, destinations;
        private MonitorNoteInput nameInput;
        private Button confirm, cancel;
        private Text caption, prompt, error;
        private Action<string> edit;

        private void BuildDialog()
        {
            dialog = Panel("LibraryDialog", transform, new Vector2(0, -78), new Vector2(1120, 626), new Color(0, 0.02f, 0.01f, 0.78f));
            card = Panel("LibraryForm", dialog, Vector2.zero, Vector2.zero, new Color(0.05f, 0.12f, 0.09f));
            caption = MonitorWidgets.Label(card, font, new Vector2(24, -22), new Vector2(592, 42), "", 28);
            prompt = MonitorWidgets.Label(card, font, new Vector2(24, -76), new Vector2(592, 108), "", 22);
            nameInput = SingleLine(card, new Vector2(24, -128), new Vector2(592, 52), "이름 입력");
            nameInput.LineSubmitted += Submit;
            destinations = MonitorWidgets.ScrollList("Destinations", "Folders", card, new Vector2(24, -124), new Vector2(592, 270));
            error = MonitorWidgets.Label(card, font, Vector2.zero, new Vector2(592, 64), "", 20);
            error.color = new Color(0.98f, 0.77f, 0.45f);
            cancel = MonitorWidgets.Button(card, font, Vector2.zero, new Vector2(146, 46), "취소", CloseDialog);
            confirm = MonitorWidgets.Button(card, font, new Vector2(470, -266), new Vector2(146, 46), "확인", () => Submit(nameInput.text));
            dialog.gameObject.SetActive(false);
        }

        private static RectTransform Panel(string name, Transform parent, Vector2 position, Vector2 size, Color color)
        {
            RectTransform panel = MonitorWidgets.Rect(name, parent, position, size);
            panel.gameObject.AddComponent<Image>().color = color;
            panel.gameObject.AddComponent<CrtMeshEffect>();
            return panel;
        }

        private void CloseDialog()
        {
            edit = null;
            if (!dialog.gameObject.activeSelf) return;
            nameInput.ReleaseFocus();
            dialog.gameObject.SetActive(false);
        }

        private void OpenDialog(string title, string message, bool moving, bool typing)
        {
            search.ReleaseFocus();
            feedback.text = error.text = "";
            caption.text = title;
            prompt.text = message;
            // The import form includes the known purpose of a file before it takes up disk space.
            float extra = typing && !moving ? Mathf.Clamp(Mathf.Ceil(prompt.preferredHeight) - 40, 0, 204) : 0;
            prompt.rectTransform.sizeDelta = new Vector2(592, typing && !moving ? 40 + extra : 108);
            card.sizeDelta = new Vector2(640, moving ? 540 : 336 + extra);
            card.anchoredPosition = new Vector2(240, moving ? -42 : -144 + extra / 2);
            error.rectTransform.anchoredPosition = new Vector2(24, moving ? -402 : -194 - extra);
            cancel.GetComponent<RectTransform>().anchoredPosition = moving ? new Vector2(470, -472) : new Vector2(308, -266 - extra);
            confirm.GetComponent<RectTransform>().anchoredPosition = new Vector2(470, -266 - extra);
            cancel.GetComponentInChildren<Text>(true).text = "취소";
            nameInput.GetComponent<RectTransform>().anchoredPosition = new Vector2(24, moving && typing ? -338 : -128 - extra);
            ((RectTransform)destinations.parent).sizeDelta = new Vector2(592, typing ? 198 : 270);
            destinations.parent.gameObject.SetActive(moving);
            if (nameInput.placeholder is Text hint) hint.text = moving ? "결과를 저장할 변수 이름 (선택)" : "이름 입력";
            nameInput.gameObject.SetActive(typing);
            confirm.gameObject.SetActive(!moving);
            dialog.gameObject.SetActive(true);
        }

        private void EditName(string title, string message, string name, Action<string> apply, bool folder)
        {
            OpenDialog(title, message, false, true);
            edit = apply;
            confirm.GetComponentInChildren<Text>().text = "저장";
            nameInput.characterLimit = folder ? KernelRuntime.LibraryFolderNameLimit : 0;
            nameInput.SetTextWithoutNotify(name);
            if (EventSystem.current != null) nameInput.FocusAtEnd();
        }

        private void ConfirmRemoval(string title, string message, Action removeItem)
        {
            OpenDialog(title, message, false, false);
            edit = _ => removeItem();
            confirm.GetComponentInChildren<Text>().text = "삭제";
        }

        private void Submit(string value)
        {
            if (edit == null) return;
            Apply(() => edit(value));
        }

        private void Apply(Action action)
        {
            if (!Interactive || !dialog.gameObject.activeSelf) return;
            try
            {
                action();
                CloseDialog();
                Refresh();
            }
            catch (CommandException failure) { error.text = failure.Message; }
        }

        private void CreateFolder()
        {
            if (!Browsing) return;
            int parent = ParentFolder;
            EditName("새 폴더", "위치   " + (parent == Root ? "자료실" : Shorten(FolderPath(parent), 494, 22)), "", name =>
            {
                int created = runtime.CreateLibraryFolder(name, parent);
                feedback.text = "폴더를 만들었습니다.";
                RevealNewFolder(created);
            }, true);
        }

        private void RevealNewFolder(int id)
        {
            tree = runtime.LibraryFolders;
            int index = 2 + FolderTree().TakeWhile(item => item.folder.id != id).Count();
            float offset = Mathf.Clamp(folderRows.anchoredPosition.y, (index + 1) * FolderPitch - FolderHeight, index * FolderPitch);
            folderRows.anchoredPosition = new Vector2(0, Mathf.Max(0, offset));
        }

        private void RenameFolder()
        {
            if (!Browsing || folderId <= Root) return;
            LibraryFolder folder = tree.First(f => f.id == folderId);
            EditName("폴더 이름 변경", Shorten(FolderPath(folder.id), 592, 22), folder.name,
                name => runtime.RenameLibraryFolder(folder.id, name), true);
        }

        private void DeleteFolder()
        {
            if (!Browsing || folderId <= Root) return;
            LibraryFolder folder = tree.First(f => f.id == folderId);
            string effect = folder.parentId == Root ? "변수는 미분류로, 하위 폴더는 최상위로 이동합니다." : "변수와 하위 폴더는 상위 폴더로 이동합니다.";
            ConfirmRemoval("폴더 삭제", "'" + Shorten(folder.name, 320, 22) + "' 폴더를 삭제할까요?\n\n" + effect, () =>
            {
                runtime.DeleteLibraryFolder(folder.id);
                folderId = folder.parentId == Root ? All : folder.parentId;
                variableRows.anchoredPosition = Vector2.zero;
            });
        }

        private void RenameVariable()
        {
            if (!Browsing || selectedId == 0) return;
            DataSlot slot = slots.First(s => s.id == selectedId);
            EditName("변수 이름 변경", "저장하면 커널에서 새 이름으로 사용할 수 있습니다.", slot.name, name =>
            {
                runtime.RenameLibraryVariable(slot.id, name);
                search.SetTextWithoutNotify("");
            }, false);
        }

        private void DeleteVariable()
        {
            if (!Browsing || selectedId == 0) return;
            DataSlot slot = slots.First(s => s.id == selectedId);
            string effect = "확보한 자료와 다른 변수는 그대로 남습니다.";
            if (slot.localFile && runtime.AvailableFile(slot.value.id) is LibraryFile file)
            {
                bool shared = slots.Any(s => s.id != slot.id && s.localFile && s.value.id == file.Id);
                var job = runtime.RunningProgram;
                bool running = job?.Uses(file.Id) == true;
                effect = file.Program ? "별칭을 삭제해도 B 디스켓에는 프로그램이 남습니다." : shared ? "같은 파일을 가리키는 다른 이름이 있어 용량은 유지됩니다." :
                    (running ? "작업이 끝나면 " : "") + file.SizeKB + " KB가 비워집니다. 원본은 다시 가져올 수 있습니다.";
            }
            ConfirmRemoval("변수 삭제", "'" + Shorten(slot.name, 320, 22) + "' 변수를 삭제할까요?\n\n" + effect,
                () => runtime.DeleteLibraryVariable(slot.id));
        }

        private void MoveFolder()
        {
            if (!Browsing || folderId <= Root) return;
            LibraryFolder folder = tree.First(f => f.id == folderId);
            ChooseDestination(folder.name, folder.parentId, folder.id, destination => runtime.MoveLibraryFolder(folder.id, destination));
        }

        private void MoveVariable()
        {
            if (!Browsing || selectedId == 0) return;
            DataSlot slot = slots.First(s => s.id == selectedId);
            ChooseDestination(slot.name, slot.folderId, 0, destination => FileVariable(slot.id, destination));
        }

        private void ChooseDestination(string name, int current, int movingFolder, Action<int> moveTo)
        {
            OpenDialog("이동할 위치 선택", Shorten(name, 430, 22) + "  이동", true, false);
            MonitorWidgets.ClearRows(destinations);
            destinations.anchoredPosition = Vector2.zero;
            int row = 0;
            void Add(int id, string label, int depth)
            {
                Button button = ListButton(destinations, FolderPitch, () => Apply(() => moveTo(id)));
                Position(button, row++, FolderPitch, current == id);
                string indent = depth == 0 ? "" : new string(' ', 2 * Math.Min(depth, 12)) + "> ";
                button.GetComponentInChildren<Text>(true).text = Shorten(indent + label, 450, 21) + (current == id ? "  (현재)" : "");
                button.interactable = id != current;
            }
            Add(Root, movingFolder == 0 ? "미분류" : "최상위", 0);
            int excludedDepth = -1;
            foreach (var item in FolderTree())
            {
                if (excludedDepth >= 0 && item.depth > excludedDepth) continue;
                excludedDepth = item.folder.id == movingFolder ? item.depth : -1;
                if (excludedDepth < 0) Add(item.folder.id, item.folder.name, item.depth);
            }
            destinations.sizeDelta = new Vector2(592, Math.Max(270, row * FolderPitch));
        }

        private void FileVariable(int variable, int destination)
        {
            runtime.MoveLibraryVariable(variable, destination);
            feedback.text = Shorten(FolderPath(destination), 288, 20) + "\n이동했습니다.";
        }

        internal void DragVariable(int id, GameObject target, bool finished)
        {
            if (!Browsing || !variables.ContainsKey(id)) return;
            Button hovered = target != null ? target.GetComponentInParent<Button>() : null;
            int destination = All;
            foreach (var row in folders)
            {
                bool highlight = row.Key != All && row.Value == hovered;
                if (highlight) destination = row.Key;
                row.Value.image.color = !finished && highlight ? MonitorWidgets.Foreground * 0.62f :
                    row.Key == folderId ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            }
            if (!finished)
            {
                feedback.text = destination == All ? "왼쪽 폴더에 놓아 이동" : Shorten(FolderPath(destination), 308, 20) + "\n이 폴더로 이동";
                return;
            }
            feedback.text = "";
            if (destination == All) return;
            try { FileVariable(id, destination); Refresh(); }
            catch (CommandException failure) { feedback.text = failure.Message; }
        }
    }

    /// <summary>Vertical drags still scroll the CRT list. A sideways drag files the variable.</summary>
    internal sealed class LibraryVariableDrag : MonoBehaviour, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private CrtScrollRect scroll;
        private LibraryMonitorPage page;
        private int id;
        private bool filing;
        internal void Initialize(LibraryMonitorPage owner, int slotId)
        {
            page = owner; id = slotId;
            scroll = GetComponentInParent<CrtScrollRect>(true);
        }
        public void OnInitializePotentialDrag(PointerEventData e) => scroll.OnInitializePotentialDrag(e);
        public void OnBeginDrag(PointerEventData e)
        {
            Vector2 delta = e.position - e.pressPosition;
            filing = e.button == PointerEventData.InputButton.Left && Mathf.Abs(delta.x) > Mathf.Abs(delta.y);
            e.eligibleForClick = false;
            if (!filing) scroll.OnBeginDrag(e);
        }
        public void OnDrag(PointerEventData e)
        {
            if (filing) page.DragVariable(id, e.pointerCurrentRaycast.gameObject, false);
            else scroll.OnDrag(e);
        }
        public void OnEndDrag(PointerEventData e)
        {
            if (filing) page.DragVariable(id, e.pointerCurrentRaycast.gameObject, true);
            else scroll.OnEndDrag(e);
            filing = false;
        }
    }
}
