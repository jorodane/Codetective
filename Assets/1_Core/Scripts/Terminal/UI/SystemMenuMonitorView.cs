using Codetective.Presentation;
using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed class SystemSaveInfo
    {
        public bool Available, Occupied, Active;
        public long Order;
        public int Day;
        public string Id, GameTime, Kind, Situation, SavedAt;
    }
    public sealed class SystemMenuActions
    {
        public Action Resume, Save, Title, Quit;
        public Action<string> NewGame, Load, SaveAs;
        public Func<string, string> DeleteSave;
        public Func<string> CurrentSlot;
        public Func<IReadOnlyList<SystemSaveInfo>> ReadSaves;
        public Func<CommandLocale> GetLanguage;
        public Action<CommandLocale> SetLanguage;
        public Func<bool> GetActionsFirst;
        public Action<bool> SetActionsFirst;
    }

    /// <summary>A system screen on the existing CRT, separate from page history and command input.</summary>
    [DisallowMultipleComponent]
    public sealed class SystemMenuMonitorView : MonoBehaviour
    {
        private const string PreferencePrefix = "Codetective.", FullscreenKey = PreferencePrefix + "Fullscreen";
        private const string Volume = "MasterVolume", Scanlines = "CrtScanlines", Noise = "CrtNoise", Effects = "MotionStrength";
        private MonitorPageHost host;
        private SystemMenuActions actions;
        private RectTransform content;
        private Font font;
        private Text heading, footer, message;
        private Texture2D office;
        private static readonly ConsoleSymbol[] StartIcons = { ConsoleSymbol.Resume, ConsoleSymbol.Folder, ConsoleSymbol.NewFile, ConsoleSymbol.Settings, ConsoleSymbol.Power };
        private static readonly ConsoleSymbol[] PauseIcons = { ConsoleSymbol.Resume, ConsoleSymbol.Disk, ConsoleSymbol.NewFile, ConsoleSymbol.Folder, ConsoleSymbol.Guide, ConsoleSymbol.Settings, ConsoleSymbol.Home };
        private string section = "main";
        private string selectedSaveId, slotConfirmationFrom;
        private IReadOnlyList<SystemSaveInfo> saveSlots = Array.Empty<SystemSaveInfo>();
        private readonly Dictionary<string, Button> saveButtons = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly List<Selectable> menuControls = new List<Selectable>();
        private readonly List<Button> settingsTabs = new List<Button>();
        private int settingsCategory;
        private bool sliderSettingsChanged;
        private bool savesRead;
        private Button loadButton, deleteButton;
        public bool IsTitle { get; private set; }
        public bool IsVisible => gameObject.activeSelf;

        public static void ApplySavedSettings(CrtScreen display = null)
        {
            PresentationMotion.Strength = PlayerPrefs.GetFloat(PreferencePrefix + Effects, 1);
            AudioListener.volume = Mathf.Clamp01(PlayerPrefs.GetFloat(PreferencePrefix + Volume, 1f));
            if (PlayerPrefs.HasKey(FullscreenKey)) Screen.fullScreen = PlayerPrefs.GetInt(FullscreenKey) != 0;
            if (display == null) return;
            display.ScanlineStrength = PlayerPrefs.GetFloat(PreferencePrefix + Scanlines, display.ScanlineStrength);
            display.NoiseStrength = PlayerPrefs.GetFloat(PreferencePrefix + Noise, display.NoiseStrength);
        }
        // Apply every drag sample immediately, but flush to disk only when leaving the page.
        private void SaveSliderSettings()
        {
            if (!sliderSettingsChanged) return;
            PlayerPrefs.Save();
            sliderSettingsChanged = false;
        }
        private void OnDisable() => SaveSliderSettings();
        public void Initialize(MonitorPageHost owner, SystemMenuActions callbacks)
        {
            host = owner; actions = callbacks ?? new SystemMenuActions(); font = host.DisplayFont;
            if (content != null) return;
            RectTransform root = (RectTransform)transform;
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            Image background = gameObject.AddComponent<Image>(); background.color = new Color(0.018f, 0.035f, 0.025f);
            gameObject.AddComponent<CrtMeshEffect>();
            ConsoleGlyph.Add(transform, ConsoleSymbol.Eye, new Vector2(64, -40), 68, ConsoleSurface.Mint);
            heading = MonitorWidgets.Caption(transform, font, new Vector2(156, -36), new Vector2(680, 76), "", 42, ConsoleSurface.Paper);
            MonitorWidgets.Caption(transform, font, new Vector2(840, -42), new Vector2(224, 64), "CODETECTIVE", 30, ConsoleSurface.Mint, TextAnchor.MiddleRight);
            MonitorWidgets.Rule(transform, 64, 122, 1000, 2);
            content = MonitorWidgets.Rect("MenuContent", transform, new Vector2(64, -142), new Vector2(1000, 470));
            MonitorWidgets.Rule(transform, 64, 620, 1000, 2);
            message = MonitorWidgets.Caption(transform, font, new Vector2(64, -624), new Vector2(1000, 38), "", 21, ConsoleSurface.Paper);
            footer = MonitorWidgets.Caption(transform, font, new Vector2(64, -662), new Vector2(1000, 30), "", 19, ConsoleSurface.Muted);
        }
        public void Show(bool title)
        {
            IsTitle = title; section = "main"; savesRead = false; selectedSaveId = null;
            host.SetOverlayVisible(this, true); transform.SetAsLastSibling(); gameObject.SetActive(true); Render();
        }
        public void Hide() => Hide(false);
        public void HideDeferred() => Hide(true);
        private void Hide(bool deferRestore)
        {
            gameObject.SetActive(false);
            if (host == null) return;
            if (deferRestore) host.ReleaseOverlay(this); else host.SetOverlayVisible(this, false);
        }
        private void OnDestroy() { if (host != null) host.ReleaseOverlay(this); }
        // Escape goes back within system screens; only the in-game root may resume gameplay.
        public bool HandleEscape()
        {
            if (IsSlotConfirmation) { Open(slotConfirmationFrom); return true; }
            if (section != "main") { Open("main"); return true; }
            return IsTitle;
        }
        public void ShowFeedback(string value) { if (message != null) message.text = value; }
        public void RefreshSaveList()
        {
            savesRead = false;
            if (isActiveAndEnabled && (IsSlotPicker || (IsTitle && section == "main"))) Render();
        }
        private bool IsSlotPicker => section == "load" || section == "new-slot" || section == "save-slot";
        private bool IsSlotConfirmation => section == "overwrite" || section == "delete-confirm";
        private void Open(string value)
        {
            if (value != section && !IsSlotConfirmation) selectedSaveId = null;
            section = value; Render();
            MotionCue.Enter(content, .14f, 1, true);
        }
        private bool CanUse => isActiveAndEnabled && host.SystemMenuVisible && host.GetComponent<TerminalController>().InteractionEnabled;
        private void Run(Action action) { if (CanUse) action?.Invoke(); }
        private void DrawOffice()
        {
            if (office == null) office = Resources.Load<Texture2D>("NightOffice");
            var frame = MonitorWidgets.Rect("NightOffice", content, new Vector2(534, -4), new Vector2(456, 456));
            if (office != null)
            {
                var art = frame.gameObject.AddComponent<RawImage>();
                art.texture = office;
                art.raycastTarget = false;
                frame.gameObject.AddComponent<CrtMeshEffect>();
            }
            else ConsoleGlyph.Add(frame, ConsoleSymbol.Eye, new Vector2(132, -132), 192, ConsoleSurface.Mint);
            foreach (int x in new[] { -8, 462 })
                foreach (int y in new[] { -8, 462 })
                {
                    MonitorWidgets.Rule(frame, x < 0 ? x : x - 24, y, 26, 2, ConsoleSurface.Mint);
                    MonitorWidgets.Rule(frame, x, y < 0 ? y : y - 24, 2, 26, ConsoleSurface.Mint);
                }
        }
        private Button Option(int row, string label, Action action, bool enabled = true)
        {
            bool main = section == "main";
            Vector2 position = main ? new Vector2(0, IsTitle ? -6 - row * 94 : -7 - row * 66) : new Vector2(268, -row * 76);
            Vector2 size = main ? new Vector2(480, IsTitle ? 76 : 56) : new Vector2(464, 58);
            Button button = MonitorWidgets.Button(content, font, position, size, label, () => { if (enabled) Run(action); });
            button.interactable = enabled;
            if (main)
            {
                button.GetComponentInChildren<Text>(true).fontSize = IsTitle ? 28 : 24;
                MonitorWidgets.Icon(button, (IsTitle ? StartIcons : PauseIcons)[row], IsTitle ? 32 : 24, 28);
            }
            menuControls.Add(button);
            return button;
        }
        private void Render()
        {
            SaveSliderSettings();
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                GameObject child = content.GetChild(i).gameObject; child.SetActive(false);
                if (Application.isPlaying) Destroy(child); else DestroyImmediate(child);
            }
            heading.text = section == "main" ? IsTitle ? "메인 메뉴" : "일시정지됨" : section == "load" ? "불러오기" : section == "new-slot" ? "새 게임 · 슬롯 선택" : section == "save-slot" ? "다른 슬롯에 저장" : section == "overwrite" ? "기존 진행을 덮어쓸까요?" : section == "delete-confirm" ? "저장 슬롯을 삭제할까요?" : section == "guide" ? "가이드" : section == "quit" ? "정말 끝내시겠습니까?" : "설정";
            message.text = "";
            saveButtons.Clear(); menuControls.Clear(); settingsTabs.Clear(); loadButton = deleteButton = null;
            footer.text = section != "main" ? "ESC 돌아가기" : IsTitle ? "↑↓ 메뉴 이동  ·  Enter 선택" : "ESC 계속하기";
            switch (section)
            {
                case "main":
                    DrawOffice();
                    if (IsTitle)
                    {
                        IReadOnlyList<SystemSaveInfo> saves = ReadSaves();
                        SystemSaveInfo latest = Latest(saves);
                        Option(0, "이어하기", () => actions.Load?.Invoke(latest.Id), latest != null && actions.Load != null);
                        Option(1, "불러오기", () => Open("load"), saves.Any(s => s.Occupied || s.Available));
                        Option(2, "처음부터", () => Open("new-slot"), actions.NewGame != null);
                        Option(3, "설정", () => Open("settings"));
                        Option(4, "끝내기", () => Open("quit"));
                        message.text = latest == null ? saves.FirstOrDefault(s => s.Occupied)?.Situation ?? "저장된 진행이 없습니다." :
                            $"최근 저장   {SlotLabel(latest.Id)}   ·   DAY {latest.Day:00}  {latest.GameTime}   {latest.Situation}".TrimEnd();
                    }
                    else
                    {
                        Option(0, "계속하기", actions.Resume);
                        Option(1, "저장하기", actions.Save);
                        Option(2, "다른 슬롯에 저장", () => Open("save-slot"), actions.SaveAs != null);
                        Option(3, "불러오기", () => Open("load"));
                        Option(4, "가이드", () => Open("guide"));
                        Option(5, "설정", () => Open("settings"));
                        Option(6, "타이틀 화면", actions.Title);
                        string slot = actions.CurrentSlot?.Invoke();
                        if (SaveHistory.IsSlotId(slot)) message.text = SlotLabel(slot) + " · 현재 진행";
                    }
                    break;
                case "load":
                case "new-slot":
                case "save-slot":
                    BuildSaveList(); break;
                case "overwrite":
                    message.text = SlotLabel(selectedSaveId) + "의 이전 진행은 새 저장으로 대체됩니다.";
                    Option(1, "취소", () => Open(slotConfirmationFrom));
                    Option(2, "덮어쓰기", () => RunSlotAction(slotConfirmationFrom, selectedSaveId)).image.color = ConsoleSurface.Caution;
                    break;
                case "delete-confirm":
                    message.text = SlotLabel(selectedSaveId) + "의 진행을 삭제합니다. 삭제한 진행은 불러올 수 없습니다.";
                    Option(1, "취소", () => Open(slotConfirmationFrom));
                    Option(2, "삭제하기", ConfirmDeleteSlot, CanDeleteSlot(SelectedSlot)).image.color = ConsoleSurface.Caution;
                    break;
                case "guide":
                    MonitorWidgets.ScrollText(content, font, Vector2.zero, new Vector2(1000, 344)).text =
                        "화면 이동\n1 터미널 · 2 상담 · 3 프로필 · 4 서랍 · 5 축음기\nESC 물건 내려놓기 → 전체 보기 → 메뉴 · F5 빠른 저장\n입력 중에는 화면 이동과 빠른 저장 단축키가 작동하지 않습니다.\n\n" +
                        "터미널\n입력창을 클릭하거나 Enter로 명령창에 돌아올 수 있습니다.\n대상 뒤에 '.'을 입력하면 권한 목록을 볼 수 있습니다.\nTab / Enter로 자동완성 확정 · 후보 이름 입력 중 Space 확정\n다음 Enter로 명령 실행 · 입력하지 않을 때 Tab / Shift+Tab 메뉴 이동\nhelp 또는 도움말로 사용 가능한 명령 확인\n\n" +
                        "커널\n명령창 위에서 자료실과 지도를 열 수 있습니다. 커널 탭을 누르면 작성하던 명령으로 돌아옵니다.\n\n" +
                        "상담소\n인물 목록에서 프로필을 보고 상담 일지를 작성할 수 있습니다.\n인물 목록 옆 스케쥴에서 날짜를 선택해 시간표를 보고, 끝난 상담의 일지를 열 수 있습니다.\n\n" +
                        "물건 확인\n물건을 끌어 옮기거나 클릭해 살펴본 뒤 ‘배치하기’를 선택하세요.\n상담 중에는 물건을 손님에게 끌어다 줄 수 있습니다.\n서랍 앞면을 클릭하면 열고 닫습니다. 우클릭하면 배치를 취소합니다.\n신문을 펼치고 기사를 클릭하면 내용을 읽을 수 있습니다.";
                    Option(5, "돌아가기", () => Open("main"));
                    break;
                case "settings": BuildSettings(); break;
                case "quit":
                    Option(1, "아니요", () => Open("main"));
                    Option(2, "예, 끝내기", actions.Quit).image.color = ConsoleSurface.Caution;
                    footer.text = "ESC 취소";
                    break;
            }
            ConfigureNavigation();
        }
        private static string SlotLabel(string id)
        {
            for (int i = 1; i <= SaveHistory.Capacity; i++) if (SaveHistory.SlotId(i) == id) return "슬롯 " + i;
            return "슬롯";
        }
        private static SystemSaveInfo Latest(IEnumerable<SystemSaveInfo> slots) =>
            slots.Where(s => s.Available).OrderByDescending(s => s.Order).ThenByDescending(s => s.SavedAt, StringComparer.Ordinal).FirstOrDefault();
        private IReadOnlyList<SystemSaveInfo> ReadSaves()
        {
            if (!savesRead)
            {
                IReadOnlyList<SystemSaveInfo> reported = actions.ReadSaves?.Invoke() ?? Array.Empty<SystemSaveInfo>();
                string error = reported.FirstOrDefault(item => item.Id == null)?.Situation;
                saveSlots = Enumerable.Range(1, SaveHistory.Capacity).Select(n =>
                {
                    string id = SaveHistory.SlotId(n);
                    return reported.FirstOrDefault(s => s.Id == id) ?? new SystemSaveInfo { Id = id, Occupied = error != null, Situation = error ?? "비어 있음" };
                }).ToArray();
                savesRead = true;
            }
            return saveSlots;
        }
        private SystemSaveInfo SelectedSlot => saveSlots.FirstOrDefault(slot => slot.Id == selectedSaveId);
        private bool IsCurrentSlot(SystemSaveInfo slot) => slot != null && !IsTitle &&
            (slot.Active || slot.Id == actions.CurrentSlot?.Invoke());
        private bool CanDeleteSlot(SystemSaveInfo slot) => slot != null && slot.Occupied &&
            actions.DeleteSave != null && !IsCurrentSlot(slot);
        private bool SlotSelectable(SystemSaveInfo slot) => section == "load" ? slot.Available || CanDeleteSlot(slot) :
            section == "new-slot" || section == "save-slot" && !IsCurrentSlot(slot);
        private string SlotPickerMessage => section == "load" ? "각 슬롯은 독립적인 현재 진행을 보관합니다." :
            section == "new-slot" ? "자동 저장과 빠른 저장은 선택한 진행 슬롯에 기록됩니다." :
            "복사해도 현재 자동 저장 슬롯은 변경되지 않습니다.";
        private void BuildSaveList()
        {
            saveSlots = ReadSaves();
            bool loading = section == "load";
            bool showDelete = actions.DeleteSave != null;
            MonitorWidgets.Label(content, font, Vector2.zero, new Vector2(1000, 38),
                loading ? (showDelete ? "불러오거나 삭제할 슬롯을 선택하세요." : "불러올 진행을 선택하세요.") :
                section == "new-slot" ? (showDelete ? "시작하거나 삭제할 슬롯을 선택하세요." : "새 진행을 저장할 슬롯을 선택하세요.") :
                showDelete ? "저장하거나 삭제할 슬롯을 선택하세요." : "현재 진행의 복사본을 저장할 슬롯을 선택하세요.", 24);
            RectTransform rows = MonitorWidgets.Rect("SaveSlots", content, new Vector2(0, -46), new Vector2(1000, 336));
            if (!saveSlots.Any(s => s.Id == selectedSaveId && SlotSelectable(s)))
                selectedSaveId = (loading ? Latest(saveSlots) ?? saveSlots.FirstOrDefault(SlotSelectable) : saveSlots.FirstOrDefault(s => SlotSelectable(s) && !s.Occupied) ??
                    saveSlots.FirstOrDefault(SlotSelectable))?.Id;
            for (int i = 0; i < saveSlots.Count; i++)
            {
                SystemSaveInfo slot = saveSlots[i];
                RectTransform row = MonitorWidgets.Rect("Save_" + slot.Id, rows, new Vector2(0, -i * 112), new Vector2(1000, 104));
                Image background = row.gameObject.AddComponent<ConsoleSurface>(); background.color = MonitorWidgets.ButtonColor; row.gameObject.AddComponent<CrtMeshEffect>();
                SystemSaveRow button = row.gameObject.AddComponent<SystemSaveRow>(); button.targetGraphic = background;
                button.onClick.AddListener(() => { if (CanUse) SelectSave(slot.Id); });
                button.Activated = () => { if (CanUse) { SelectSave(slot.Id); ActivateSelectedSlot(); } };
                button.Focused = () => { if (CanUse) SelectSave(slot.Id); };
                SaveCell(row, "Slot", Vector2.zero, new Vector2(132, 104),
                    SlotLabel(slot.Id) + (IsCurrentSlot(slot) ? "\n현재 진행" : ""), 20, TextAnchor.MiddleCenter);
                SaveCell(row, "GameTime", new Vector2(140, 0), new Vector2(156, 104), slot.Available ? "DAY " + slot.Day + "\n" + slot.GameTime : slot.Occupied ? "읽기 실패" : "—", 25, TextAnchor.MiddleCenter);
                SaveCell(row, "Situation", new Vector2(304, 0), new Vector2(696, 60), slot.Situation ?? (slot.Available ? "" : "비어 있음"), 21, TextAnchor.MiddleLeft, 122);
                SaveCell(row, "SavedAt", new Vector2(304, -64), new Vector2(696, 40), slot.SavedAt, 19, TextAnchor.MiddleLeft);
                Text kind = MonitorWidgets.Label(row, font, new Vector2(872, -10), new Vector2(116, 40), slot.Kind ?? "", 19); kind.alignment = TextAnchor.MiddleRight;
                button.interactable = SlotSelectable(slot); menuControls.Add(button); saveButtons[slot.Id] = button;
            }
            string action = loading ? "이 슬롯 불러오기" : section == "new-slot" ? "이 슬롯에서 시작" : "이 슬롯에 저장";
            loadButton = MonitorWidgets.Button(content, font, new Vector2(0, -398), new Vector2(showDelete ? 494 : 650, 52), action, () =>
            { if (CanUse) ActivateSelectedSlot(); });
            loadButton.image.color = MonitorWidgets.SelectedButtonColor;
            menuControls.Add(loadButton);
            if (showDelete)
            {
                deleteButton = MonitorWidgets.Button(content, font, new Vector2(510, -398), new Vector2(240, 52), "슬롯 삭제", () => Run(RequestDeleteSlot));
                deleteButton.image.color = ConsoleSurface.Caution;
                menuControls.Add(deleteButton);
            }
            menuControls.Add(MonitorWidgets.Button(content, font, new Vector2(showDelete ? 766 : 674, -398), new Vector2(showDelete ? 234 : 326, 52), "돌아가기", () => Run(() => Open("main"))));
            SelectSave(selectedSaveId);
        }
        private void ActivateSelectedSlot()
        {
            SystemSaveInfo slot = saveSlots.FirstOrDefault(s => s.Id == selectedSaveId && SlotSelectable(s));
            if (slot == null) return;
            if (section == "load") { if (slot.Available) actions.Load?.Invoke(slot.Id); return; }
            if (slot.Occupied)
            {
                slotConfirmationFrom = section;
                section = "overwrite"; Render(); return;
            }
            RunSlotAction(section, slot.Id);
        }
        private void RequestDeleteSlot()
        {
            if (!IsSlotPicker || !CanDeleteSlot(SelectedSlot)) return;
            slotConfirmationFrom = section;
            section = "delete-confirm";
            Render();
        }
        private void ConfirmDeleteSlot()
        {
            SystemSaveInfo slot = SelectedSlot;
            if (section != "delete-confirm" || !CanDeleteSlot(slot)) return;
            string feedback = actions.DeleteSave(slot.Id);
            savesRead = false;
            Open(slotConfirmationFrom);
            ShowFeedback(feedback);
        }
        private void RunSlotAction(string mode, string id)
        {
            if (!SaveHistory.IsSlotId(id)) return;
            Open("main");
            if (mode == "new-slot") actions.NewGame?.Invoke(id);
            else if (mode == "save-slot") actions.SaveAs?.Invoke(id);
        }
        private void SaveCell(Transform row, string name, Vector2 position, Vector2 size, string value, int fontSize, TextAnchor alignment, float reservedRight = 0)
        {
            RectTransform cell = MonitorWidgets.Rect(name, row, position, size);
            Image background = cell.gameObject.AddComponent<Image>(); background.color = new Color(0, 0, 0, 0.16f); background.raycastTarget = false;
            cell.gameObject.AddComponent<CrtMeshEffect>();
            Text label = MonitorWidgets.Label(cell, font, new Vector2(14, -4), size - new Vector2(28 + reservedRight, 8), value ?? "", fontSize);
            label.alignment = alignment;
            ConsoleTypography.Fit(label, 16);
            if (name == "SavedAt") label.color = ConsoleSurface.Muted;
            if (name == "GameTime") label.color = ConsoleSurface.Mint;
        }
        private void ConfigureNavigation(bool focus = true)
        {
            Selectable[] enabled = menuControls.Where(b => b != null && b.isActiveAndEnabled && b.interactable).ToArray();
            for (int i = 0; i < enabled.Length; i++)
            {
                Selectable previous = enabled[(i + enabled.Length - 1) % enabled.Length], next = enabled[(i + 1) % enabled.Length];
                enabled[i].navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = previous, selectOnDown = next,
                    selectOnLeft = previous, selectOnRight = next };
            }
            if (section == "settings") ConfigureSettingsNavigation(enabled);
            if (focus && EventSystem.current != null && enabled.Length > 0)
                DefaultFocus()?.Select();
        }
        private Selectable DefaultFocus()
        {
            if (section == "settings" && settingsTabs.Count > settingsCategory) return settingsTabs[settingsCategory];
            if (IsSlotPicker && selectedSaveId != null && saveButtons.TryGetValue(selectedSaveId, out Button selected) && selected.interactable) return selected;
            return menuControls.FirstOrDefault(control => control != null && control.isActiveAndEnabled && control.interactable);
        }
        private void LateUpdate()
        {
            if (!CanUse || EventSystem.current == null) return;
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null || !selected.activeInHierarchy || !selected.transform.IsChildOf(transform))
                DefaultFocus()?.Select();
        }
        public void SelectSave(string id)
        {
            if (id != null && !saveSlots.Any(s => s.Id == id && SlotSelectable(s))) return;
            selectedSaveId = id;
            foreach (var pair in saveButtons) pair.Value.image.color = pair.Key == id ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            SystemSaveInfo slot = SelectedSlot;
            if (loadButton != null)
                loadButton.interactable = slot != null && (section == "load" ? slot.Available && actions.Load != null :
                    section == "new-slot" ? actions.NewGame != null : actions.SaveAs != null);
            if (deleteButton != null)
                deleteButton.interactable = CanDeleteSlot(slot);
            if (IsSlotPicker)
            {
                message.text = deleteButton != null && IsCurrentSlot(slot) ? "현재 진행 슬롯은 타이틀 화면에서 삭제할 수 있습니다." :
                    SlotPickerMessage;
                ConfigureNavigation(focus: false);
            }
        }
        private void BuildSettings()
        {
            string[] categories = { "게임플레이", "비디오", "오디오", "입력" };
            for (int i = 0; i < categories.Length; i++)
            {
                int index = i;
                RectTransform rect = MonitorWidgets.Rect(categories[i], content, new Vector2(i * 254, 0), new Vector2(238, 48));
                Image image = rect.gameObject.AddComponent<ConsoleSurface>(); image.color = i == settingsCategory ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
                rect.gameObject.AddComponent<CrtMeshEffect>();
                SystemSettingChoice tab = rect.gameObject.AddComponent<SystemSettingChoice>(); tab.targetGraphic = image;
                Text text = MonitorWidgets.Label(rect, font, new Vector2(6, -4), new Vector2(226, 40), categories[i], 22); text.alignment = TextAnchor.MiddleCenter;
                tab.Caption = text;
                tab.Adjust = direction => Run(() => ShowSettingsCategory(index + direction, false));
                tab.onClick.AddListener(() => Run(() => ShowSettingsCategory(index, true)));
                settingsTabs.Add(tab); menuControls.Add(tab);
            }
            RectTransform page = MonitorWidgets.Rect("SettingsPage", content, new Vector2(0, -78), new Vector2(1000, 296));
            switch (settingsCategory)
            {
                case 0:
                    AddSettingChoice(page, "언어", () => (actions.GetLanguage?.Invoke() ?? CommandLocale.Korean) == CommandLocale.Korean ? "한국어" : "English",
                        () => actions.SetLanguage?.Invoke((actions.GetLanguage?.Invoke() ?? CommandLocale.Korean) == CommandLocale.Korean ? CommandLocale.English : CommandLocale.Korean), actions.SetLanguage != null);
                    AddSettingChoice(page, "권한 목록 순서", () => (actions.GetActionsFirst?.Invoke() ?? true) ? "행동 먼저" : "속성 먼저",
                        () => actions.SetActionsFirst?.Invoke(!(actions.GetActionsFirst?.Invoke() ?? true)), actions.SetActionsFirst != null);
                    break;
                case 1:
                    bool fullscreen = Screen.fullScreen;
                    AddSettingChoice(page, "화면", () => fullscreen ? "전체 화면" : "창 모드", () =>
                    { fullscreen = !fullscreen; Screen.fullScreen = fullscreen; PlayerPrefs.SetInt(FullscreenKey, fullscreen ? 1 : 0); PlayerPrefs.Save(); });
                    CrtScreen display = host.GetComponentInParent<CrtScreen>(true);
                    if (display != null)
                    {
                        AddSettingSlider(page, Scanlines, "CRT 주사선 강도", display.ScanlineStrength, value => display.ScanlineStrength = value);
                        AddSettingSlider(page, Noise, "CRT 노이즈 강도", display.NoiseStrength, value => display.NoiseStrength = value);
                    }
                    AddSettingSlider(page, Effects, "연출 강도", PresentationMotion.Strength, value => PresentationMotion.Strength = value);
                    break;
                case 2:
                    AddSettingSlider(page, Volume, "음량", AudioListener.volume, value => AudioListener.volume = value);
                    break;
                case 3:
                    string[,] bindings = { { "뒤로 / 메뉴", "ESC" }, { "화면 이동", "1 / 2 / 3 / 4 / 5" },
                        { "권한 확정", "Tab / Enter · 후보 이름 입력 중 Space" }, { "페이지 이동", "Tab / Shift+Tab (입력 중 제외)" }, { "빠른 저장", "F5" },
                        { "물건 확인 / 배치", "마우스 왼쪽 버튼 / 배치하기" }, { "배치 취소", "마우스 오른쪽 버튼" } };
                    for (int i = 0; i < bindings.GetLength(0); i++)
                    {
                        MonitorWidgets.Label(page, font, new Vector2(20, -i * 34), new Vector2(330, 32), bindings[i, 0], 22);
                        MonitorWidgets.Label(page, font, new Vector2(370, -i * 34), new Vector2(610, 32), bindings[i, 1], 22);
                    }
                    break;
            }
            menuControls.Add(MonitorWidgets.Button(content, font, new Vector2(674, -398), new Vector2(326, 52), "돌아가기", () => Run(() => Open("main"))));
            footer.text = "↑↓ 항목 · ←→ 값 조절 · Enter 선택 · ESC 돌아가기";
            message.text = settingsCategory == 3 ? "ESC 물건 내려놓기 → 전체 보기 → 메뉴" : "설정은 변경 즉시 적용되고 저장됩니다.";
        }
        private void ShowSettingsCategory(int index, bool focusBody)
        {
            settingsCategory = (index + 4) % 4; Render();
            if (focusBody) menuControls.FirstOrDefault(control => !settingsTabs.Contains(control as Button) && control.interactable)?.Select();
        }
        private static Image SettingRow(Transform parent, string name)
        {
            RectTransform row = MonitorWidgets.Rect(name, parent, new Vector2(0, -88 * parent.childCount), new Vector2(1000, 76));
            Image background = row.gameObject.AddComponent<ConsoleSurface>(); background.color = MonitorWidgets.ButtonColor; row.gameObject.AddComponent<CrtMeshEffect>();
            return background;
        }
        private void AddSettingChoice(Transform parent, string label, Func<string> value, Action change, bool enabled = true)
        {
            Image background = SettingRow(parent, label);
            RectTransform row = background.rectTransform;
            var choice = row.gameObject.AddComponent<SystemSettingChoice>(); choice.targetGraphic = background; choice.interactable = enabled;
            MonitorWidgets.Label(row, font, new Vector2(18, -12), new Vector2(390, 48), label, 26);
            Text current = MonitorWidgets.Label(row, font, new Vector2(430, -12), new Vector2(550, 48), value(), 26); current.alignment = TextAnchor.MiddleRight;
            choice.Caption = current; current.color = ConsoleSurface.Mint;
            choice.Adjust = _ => Run(() => { change(); current.text = value(); });
            choice.onClick.AddListener(() => choice.Adjust?.Invoke(1)); menuControls.Add(choice);
        }
        private void AddSettingSlider(Transform parent, string id, string label, float initial, Action<float> apply)
        {
            Image background = SettingRow(parent, id);
            RectTransform row = background.rectTransform;
            var slider = row.gameObject.AddComponent<CrtSlider>(); slider.targetGraphic = background; slider.minValue = 0; slider.maxValue = 1;
            MonitorWidgets.Label(row, font, new Vector2(18, -12), new Vector2(320, 48), label, 26);
            RectTransform track = MonitorWidgets.Rect(id + "Track", row, new Vector2(350, -26), new Vector2(480, 24));
            Image trackImage = track.gameObject.AddComponent<Image>(); trackImage.color = new Color(0.02f, 0.04f, 0.03f); track.gameObject.AddComponent<CrtMeshEffect>();
            RectTransform fill = MonitorWidgets.Rect(id + "Fill", track, Vector2.zero, new Vector2(480, 24));
            fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one; fill.offsetMin = fill.offsetMax = Vector2.zero;
            Image gauge = fill.gameObject.AddComponent<Image>(); gauge.color = MonitorWidgets.Foreground;
            gauge.raycastTarget = false; fill.gameObject.AddComponent<CrtMeshEffect>();
            slider.fillRect = fill; slider.Track = track;
            Text percentage = MonitorWidgets.Label(row, font, new Vector2(860, -12), new Vector2(120, 48), "", 26); percentage.alignment = TextAnchor.MiddleRight;
            void RefreshPercentage() => percentage.text = Mathf.RoundToInt(slider.value * 100) + "%";
            slider.SetValueWithoutNotify(initial); RefreshPercentage();
            slider.onValueChanged.AddListener(value =>
            {
                if (!CanUse) return;
                apply(value);
                RefreshPercentage();
                PlayerPrefs.SetFloat(PreferencePrefix + id, value);
                sliderSettingsChanged = true;
            });
            menuControls.Add(slider);
        }
        private void ConfigureSettingsNavigation(Selectable[] enabled)
        {
            Selectable[] rows = enabled.Where(control => !settingsTabs.Contains(control as Button)).ToArray();
            Button active = settingsTabs[settingsCategory];
            for (int i = 0; i < settingsTabs.Count; i++)
                settingsTabs[i].navigation = new Navigation { mode = Navigation.Mode.Explicit,
                    selectOnLeft = settingsTabs[(i + settingsTabs.Count - 1) % settingsTabs.Count], selectOnRight = settingsTabs[(i + 1) % settingsTabs.Count],
                    selectOnUp = rows.LastOrDefault(), selectOnDown = rows.FirstOrDefault() };
            for (int i = 0; i < rows.Length; i++)
                rows[i].navigation = new Navigation { mode = Navigation.Mode.Explicit,
                    selectOnUp = i == 0 ? (Selectable)active : rows[i - 1], selectOnDown = i + 1 == rows.Length ? (Selectable)active : rows[i + 1] };
        }
    }
}
