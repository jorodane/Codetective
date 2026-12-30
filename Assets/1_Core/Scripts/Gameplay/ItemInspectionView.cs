using Codetective.Interaction;
using Codetective.Operations;
using Codetective.Terminal;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    /// <summary>The left side handles picking a printed area or dragging the held object.</summary>
    internal sealed class ItemInspectionView : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IDragHandler, IScrollHandler
    {
        private ItemCarryController carry;
        private KernelGameController controller;
        private DeskFloppy floppy;
        private ClinicItem prop;
        private RectTransform recipients;
        private ScrollRect handoff;
        private ConsultationLine handoffLine;
        private int handoffRevision;
        private RectTransform panel;
        private CanvasGroup panelVisibility;
        private Text title, description, hint, alternateLabel;
        private Button use, reset, alternate, place, close;
        private HoldableItem displayed;
        private bool dragged;

        public static ItemInspectionView Create(Transform parent, Font font, KernelGameController game)
        {
            RectTransform pointer = OverlayWidgets.Rect("InspectItemPointer", parent, Vector2.zero, Vector2.zero);
            SetBounds(pointer, Vector2.zero, new Vector2(HoldableItem.InspectionLaneWidth, 1), Vector2.zero, Vector2.zero);
            Image surface = pointer.gameObject.AddComponent<Image>();
            surface.color = Color.clear;
            surface.canvasRenderer.cullTransparentMesh = false;
            var view = pointer.gameObject.AddComponent<ItemInspectionView>();
            view.carry = game.Carry;
            view.controller = game;
            view.BuildPanel(parent, font, game);
            view.Show(null);
            return view;
        }

        private void BuildPanel(Transform parent, Font font, KernelGameController game)
        {
            panel = OverlayWidgets.Rect("HeldObjectDetails", parent, Vector2.zero, Vector2.zero);
            SetBounds(panel, new Vector2(0.65f, 0.15f), new Vector2(0.967f, 0.85f), Vector2.zero, Vector2.zero);
            panel.gameObject.AddComponent<ConsoleSurface>().color = ConsoleSurface.Panel;
            panelVisibility = panel.gameObject.AddComponent<CanvasGroup>();
            RectTransform line = OverlayWidgets.Rect("HeaderRule", panel, Vector2.zero, Vector2.zero);
            SetBounds(line, new Vector2(0, 1), Vector2.one, new Vector2(0, -2), Vector2.zero);
            Image accent = line.gameObject.AddComponent<Image>(); accent.color = ConsoleSurface.Amber; accent.raycastTarget = false;

            title = Label("ItemName", font, 32, new Vector2(0, 0.78f), new Vector2(1, 1), new Vector2(24, 8), new Vector2(-24, -22));
            title.color = ConsoleSurface.Amber;
            description = Label("ItemDescription", font, 20, Vector2.zero, new Vector2(1, 0.78f), new Vector2(24, 226), new Vector2(-24, 0));
            // Reserve the three action rows before flowing description and hints.
            description.lineSpacing = 1.18f;
            hint = Label("InspectionHint", font, 17, Vector2.zero, Vector2.right, new Vector2(24, 168), new Vector2(-24, 220));
            hint.alignment = TextAnchor.MiddleLeft;
            hint.color = ConsoleSurface.Muted;

            use = Action(font, "사용하기", 0, 1, 116, UseItem);
            var viewport = OverlayWidgets.Rect("Handoff", panel, Vector2.zero, Vector2.zero);
            SetBounds(viewport, Vector2.zero, new Vector2(1, 0.78f), new Vector2(24, 168), new Vector2(-24, 0));
            viewport.gameObject.AddComponent<Image>().color = new Color(0.05f, 0.08f, 0.07f);
            viewport.gameObject.AddComponent<RectMask2D>();
            recipients = OverlayWidgets.Rect("Recipients", viewport, Vector2.zero, Vector2.zero);
            recipients.anchorMax = Vector2.one;
            handoff = viewport.gameObject.AddComponent<ScrollRect>();
            handoff.content = recipients;
            handoff.viewport = viewport;
            handoff.horizontal = false;
            handoff.movementType = ScrollRect.MovementType.Clamped;
            handoff.scrollSensitivity = 40;
            handoff.gameObject.SetActive(false);
            reset = Action(font, "정면으로", 0, 0.5f, 68, () => carry.ResetInspectionRotation());
            alternate = Action(font, "", 0.5f, 1, 68, () => carry.ShowAlternateInspectionView());
            alternate.name = "ItemAlternateView";
            alternateLabel = alternate.GetComponentInChildren<Text>();
            alternateLabel.resizeTextForBestFit = true;
            alternateLabel.resizeTextMinSize = 13;
            alternateLabel.resizeTextMaxSize = alternateLabel.fontSize;
            close = Action(font, "닫기", 0, 0.5f, 20, game.CloseItemInspection);
            place = Action(font, "배치하기", 0.5f, 1, 20, game.BeginItemPlacement);
            place.image.color = ConsoleSurface.Active;
        }

        private Text Label(string name, Font font, int size, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        {
            Text label = OverlayWidgets.Label(panel, font, Vector2.zero, Vector2.zero, "", size);
            label.name = name;
            SetBounds(label.rectTransform, min, max, lower, upper);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = size - 5;
            label.resizeTextMaxSize = size;
            return label;
        }

        private Button Action(Font font, string label, float left, float right, float bottom, System.Action action)
        {
            Button button = OverlayWidgets.Button(panel, font, Vector2.zero, Vector2.one, label, action);
            SetBounds((RectTransform)button.transform, new Vector2(left, 0), new Vector2(right, 0),
                new Vector2(left == 0 ? 24 : 5, bottom), new Vector2(right == 1 ? -24 : -5, bottom + 40));
            SetBounds(button.GetComponentInChildren<Text>().rectTransform, Vector2.zero, Vector2.one, new Vector2(3, 3), new Vector2(-3, -3));
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        private static void SetBounds(RectTransform rect, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper)
        { rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = lower; rect.offsetMax = upper; }

        private void UseItem()
        {
            if (displayed == null || displayed != carry.HeldItem || !carry.IsExamining || !carry.CanManipulate) return;
            if (prop == null) { carry.TryUse(false); return; }
            if (handoff.gameObject.activeSelf) { CloseHandoff(); return; }

            var world = controller.Runtime;
            var source = prop;
            var line = handoffLine = world.CurrentConsultation;
            handoff.gameObject.SetActive(true);
            description.gameObject.SetActive(false);
            hint.gameObject.SetActive(false);
            use.GetComponentInChildren<Text>().text = "돌아가기";
            float y = 0;
            void Row(string label, float height, System.Action choose)
            {
                var button = OverlayWidgets.Button(recipients, title.font, new Vector2(0, -y), new Vector2(0, height), label, choose);
                var rect = (RectTransform)button.transform;
                rect.anchorMax = Vector2.one;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                var text = button.GetComponentInChildren<Text>();
                SetBounds(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(6, 2), new Vector2(-6, -2));
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 13;
                text.resizeTextMaxSize = 19;
                y += height + 6;
            }
            for (int i = 0; i < (line?.ResponseCount ?? 0); i++)
            {
                int index = i;
                var route = ConsultationFlow.Route(line, i);
                if (route?.exchange != ConsultationExchange.ToGuest || route.itemId != source.ObjectId ||
                    world.ConsultationChoiceDenial(i, source.ObjectId) != null) continue;
                Row(world.CurrentAppointment.patientName + " · " + ObjectReferenceText.PlainText(line.responses[i]), 64,
                    () => controller.GiveToGuest(source, line, index));
            }
            foreach (var thread in world.Threads)
                Row(world.ObjectName(thread.Id), 44, () => controller.GiveToThread(source, thread));
            recipients.sizeDelta = new Vector2(0, Mathf.Max(0, y - 6));
            recipients.anchoredPosition = Vector2.zero;
            handoff.StopMovement();
            RefreshHandoff();
        }

        private void RefreshHandoff()
        {
            var world = controller.Runtime;
            if (!ReferenceEquals(handoffLine, world.CurrentConsultation)) { CloseHandoff(); return; }
            handoffRevision = world.Revision;
            int first = recipients.childCount - world.Threads.Count;
            for (int i = 0; i < world.Threads.Count; i++)
            {
                var thread = world.Threads[i];
                var row = recipients.GetChild(first + i).GetComponent<Button>();
                string denial = world.ThreadHandoffDenial(thread);
                row.interactable = denial == null;
                row.GetComponentInChildren<Text>().text = world.ObjectName(thread.Id) + " · " + (denial ?? "인수 요청");
            }
        }

        private void CloseHandoff()
        {
            if (!handoff.gameObject.activeSelf) return;
            handoff.gameObject.SetActive(false);
            while (recipients.childCount > 0)
            {
                var row = recipients.GetChild(0);
                row.gameObject.SetActive(false);
                row.SetParent(null, false);
                ProfileModelUtility.Dispose(row.gameObject);
            }
            handoffLine = null;
            description.gameObject.SetActive(true);
            hint.gameObject.SetActive(true);
            use.GetComponentInChildren<Text>(true).text = "건네기";
        }

        public void Show(HoldableItem item)
        {
            bool visible = item != null;
            panel.gameObject.SetActive(visible);
            gameObject.SetActive(visible);
            if (!visible || item != displayed) CloseHandoff();
            if (!visible) { displayed = null; prop = null; return; }
            if (displayed != item)
            {
                displayed = item;
                panelVisibility.alpha = 0;
                panel.SetAsLastSibling();
                title.text = item.DisplayName;
                description.text = item.Description;
                hint.text = (item.Use == HeldItemUse.Newspaper ? "기사를 클릭해 전문 보기\n" : "") + "드래그로 회전 · 휠로 확대/축소";
                floppy = item.GetComponent<DeskFloppy>();
                prop = item.GetComponent<ClinicItem>();
                if (prop != null && prop.IsRoomProp) prop = null;
                use.gameObject.SetActive(prop != null || floppy != null || item.HasUseAction);
                use.GetComponentInChildren<Text>(true).text = prop != null ? "건네기" : floppy == null ? "사용하기" :
                    (floppy.Program ? "B" : "A") + " 드라이브에 넣기";
                alternate.gameObject.SetActive(item.HasAlternateView);
                alternateLabel.text = item.AlternateViewLabel;
            }
            panelVisibility.alpha = Application.isPlaying ? Mathf.MoveTowards(panelVisibility.alpha, 1, Time.unscaledDeltaTime / 0.22f) : 1;
            use.interactable = reset.interactable = alternate.interactable = place.interactable = close.interactable = carry.CanManipulate;
            if (floppy != null && !controller.Runtime.CanSwapDisk(floppy.Program)) use.interactable = false;
            if (handoff.gameObject.activeSelf && (handoffRevision != controller.Runtime.Revision ||
                !ReferenceEquals(handoffLine, controller.Runtime.CurrentConsultation))) RefreshHandoff();
        }

        private Button PrintedButton(PointerEventData pointer) => carry.CanManipulate && carry.IsExamining &&
            displayed != null && displayed == carry.HeldItem && displayed.TryGetComponent(out PaperDocument paper) ? paper.PrintedButtonAt(pointer) : null;

        public void OnPointerDown(PointerEventData pointer)
        { if (pointer.button == PointerEventData.InputButton.Left) dragged = false; }

        public void OnPointerClick(PointerEventData pointer)
        {
            if (pointer.button == PointerEventData.InputButton.Left && !pointer.dragging && !dragged)
                PrintedButton(pointer)?.onClick.Invoke();
        }

        public void OnDrag(PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left || displayed != carry.HeldItem) return;
            dragged = true;
            carry.RotateInspection(new Vector2(-pointer.delta.x, pointer.delta.y) * (235f / Mathf.Max(1, Screen.height)));
        }

        public void OnScroll(PointerEventData pointer) { if (displayed == carry.HeldItem) carry.ZoomInspection(pointer.scrollDelta.y); }
    }
}
