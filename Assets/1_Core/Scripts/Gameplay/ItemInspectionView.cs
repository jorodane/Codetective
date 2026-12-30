using Codetective.Presentation;
using Codetective.Interaction;
using Codetective.Operations;
using Codetective.Room;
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
        private Text title, description, hint, alternateLabel, category;
        private ScrollRect details;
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
            RoomSurface.Folio(panel);
            panelVisibility = panel.gameObject.AddComponent<CanvasGroup>();
            RoomIcon.Add(panel, RoomSymbol.Record, new Vector2(24, -21), 21, RoomSurface.Rust);
            category = Label("RecordType", font, 17, Vector2.up, Vector2.one, new Vector2(51, -45), new Vector2(-64, -18));
            category.alignment = TextAnchor.MiddleLeft;
            category.color = RoomSurface.Rust;
            title = Label("ItemName", font, 30, new Vector2(0, 0.78f), Vector2.one, new Vector2(24, 8), new Vector2(-24, -45));
            title.alignment = TextAnchor.MiddleLeft;
            title.color = RoomSurface.Ink;
            var rule = RoomSurface.Rule(panel, Vector2.zero, Vector2.zero, RoomSurface.Bronze);
            SetBounds(rule.rectTransform, new Vector2(0, 0.78f), new Vector2(1, 0.78f), new Vector2(24, 3), new Vector2(-24, 5));
            // The action rows stay fixed when an unusually long record needs scrolling.
            details = ScrollArea("RecordBody", 226);
            description = OverlayWidgets.Label(details.viewport, font, Vector2.zero, Vector2.zero, "", 20);
            description.name = "ItemDescription";
            description.rectTransform.anchorMax = Vector2.one;
            description.rectTransform.sizeDelta = new Vector2(-10, 0);
            description.color = RoomSurface.Ink;
            description.lineSpacing = 1.22f;
            description.verticalOverflow = VerticalWrapMode.Overflow;
            description.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            details.content = description.rectTransform;
            RoomSurface.MarkScroll(details);
            hint = Label("InspectionHint", font, 17, Vector2.zero, Vector2.right, new Vector2(24, 168), new Vector2(-24, 220));
            hint.alignment = TextAnchor.MiddleLeft;
            hint.color = RoomSurface.Rust;

            use = Action(font, "사용하기", 0, 1, 116, UseItem);
            handoff = ScrollArea("Handoff", 168);
            recipients = OverlayWidgets.Rect("Recipients", handoff.viewport, Vector2.zero, Vector2.zero);
            recipients.anchorMax = Vector2.one;
            handoff.content = recipients;
            RoomSurface.MarkScroll(handoff);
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
            ((RoomButton)place).SetFinish(RoomFinish.Seal);
        }

        private ScrollRect ScrollArea(string name, float bottom)
        {
            var viewport = OverlayWidgets.Rect(name, panel, Vector2.zero, Vector2.zero);
            SetBounds(viewport, Vector2.zero, new Vector2(1, 0.78f), new Vector2(24, bottom), new Vector2(-24, -12));
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;
            return scroll;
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
            Button button = OverlayWidgets.RoomControl(panel, font, Vector2.zero, Vector2.one, label, action, RoomFinish.PaperKey);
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
            details.gameObject.SetActive(false);
            hint.gameObject.SetActive(false);
            use.GetComponentInChildren<Text>().text = "돌아가기";
            float y = 0;
            void Row(string label, float height, System.Action choose)
            {
                var button = OverlayWidgets.RoomControl(recipients, title.font, new Vector2(0, -y), new Vector2(-8, height), label, choose, RoomFinish.PaperKey);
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
            details.gameObject.SetActive(true);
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
                category.text = item.Use == HeldItemUse.Newspaper ? "신문 열람" : item.Use == HeldItemUse.Floppy ? "플로피 디스크" : "물건 조사";
                description.text = item.Description;
                details.StopMovement();
                description.rectTransform.anchoredPosition = Vector2.zero;
                hint.text = (item.Use == HeldItemUse.Newspaper ? "기사를 클릭해 전문 보기\n" : "") + "드래그로 회전 · 휠로 확대/축소";
                floppy = item.GetComponent<DeskFloppy>();
                prop = item.GetComponent<ClinicItem>();
                if (prop != null && prop.IsRoomProp) prop = null;
                use.gameObject.SetActive(prop != null || floppy != null || item.HasUseAction);
                use.GetComponentInChildren<Text>(true).text = prop != null ? "건네기" : floppy == null ? "사용하기" :
                    (floppy.Program ? "B" : "A") + " 드라이브에 넣기";
                bool hasAction = use.gameObject.activeSelf;
                hint.rectTransform.anchoredPosition = new Vector2(24, hasAction ? 220 : 172);
                details.viewport.offsetMin = new Vector2(24, hasAction ? 226 : 178);
                alternate.gameObject.SetActive(item.HasAlternateView);
                SetBounds((RectTransform)reset.transform, Vector2.zero, new Vector2(item.HasAlternateView ? 0.5f : 1, 0),
                    new Vector2(24, 68), new Vector2(item.HasAlternateView ? -5 : -24, 108));
                alternateLabel.text = item.AlternateViewLabel;
            }
            panelVisibility.alpha = PresentationMotion.Enabled
                ? PresentationMotion.Advance(panelVisibility.alpha, .22f * PresentationMotion.Strength, Time.unscaledDeltaTime) : 1;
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
