using System;
using System.Collections.Generic;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed class TerminalInspectionView : MonoBehaviour
    {
        private static readonly string[] Korean = { "앞면", "오른쪽", "뒷면", "왼쪽", "윗면", "아랫면" };
        private static readonly string[] English = { "Front", "Right", "Back", "Left", "Top", "Bottom" };
        private readonly Button[] sides = new Button[6];
        private EvidenceDiagram diagram;
        private EvidenceInspection view;
        private TerminalController terminal;
        private KernelRuntime runtime;
        private Font font;
        private Text title, caption, feedback, orientation, hint, reference;
        private Button close, insert, original;
        private Action dismiss;
        private bool ko, choosingTool;
        private RectTransform divider, lowerRule, notes;
        private IReadOnlyList<FrameMark> drawing;
        private int revision;
        private bool Current => gameObject.activeInHierarchy && terminal.InteractionEnabled && view != null && runtime.ActiveInspection == view;

        private void OnDisable()
        {
            view = null;
            runtime = null;
            drawing = null;
        }

        internal static TerminalInspectionView Create(Transform parent, Font font, TerminalController controller, Action dismiss)
        {
            var root = MonitorWidgets.Rect("EvidenceInspection", parent, new Vector2(18, -78), new Vector2(1084, 610));
            root.gameObject.AddComponent<Image>().color = ConsoleSurface.Panel;
            root.gameObject.AddComponent<CrtMeshEffect>();
            var panel = root.gameObject.AddComponent<TerminalInspectionView>();
            panel.font = font;
            panel.terminal = controller;
            panel.dismiss = dismiss;
            panel.Build();
            return panel;
        }

        private void Build()
        {
            Text Label(int x, int y, int w, int h, int size, TextAnchor align = TextAnchor.MiddleLeft)
            {
                Text text = MonitorWidgets.Label(transform, font, new Vector2(x, -y), new Vector2(w, h), "", size);
                text.alignment = align;
                Fit(text, size);
                return text;
            }
            Button Control(string id, int x, int y, int w, string label, Action action)
            {
                var button = MonitorWidgets.Button(transform, font, new Vector2(x, -y), new Vector2(w, 44), label,
                    () => { if (Current) action(); });
                button.name = id;
                Fit(button.GetComponentInChildren<Text>(true), 21);
                return button;
            }
            RectTransform Rule(int x, int y, int w, int h)
            {
                var bar = MonitorWidgets.Rect("Rule", transform, new Vector2(x, -y), new Vector2(w, h));
                var image = bar.gameObject.AddComponent<Image>();
                image.raycastTarget = false;
                image.color = MonitorWidgets.SelectedButtonColor;
                bar.gameObject.AddComponent<CrtMeshEffect>();
                return bar;
            }
            title = Label(18, 10, 440, 48, 26);
            title.color = ConsoleSurface.Mint;
            Control("PreviousFace", 480, 12, 52, "<", () => Rotate(-1, 0));
            orientation = Label(536, 12, 140, 44, 22, TextAnchor.MiddleCenter);
            orientation.color = ConsoleSurface.Amber;
            Control("NextFace", 680, 12, 52, ">", () => Rotate(1, 0));
            original = Control("InsertOriginal", 768, 12, 178, "", () =>
            {
                if (choosingTool) terminal.CancelInspectionTools();
                else Insert(view.Id);
            });
            close = Control("Close", 954, 12, 114, "", dismiss);
            Rule(16, 66, 1052, 2); divider = Rule(750, 84, 2, 508);
            var surface = MonitorWidgets.Rect("Diagram", transform, new Vector2(16, -86),
                new Vector2(InspectionDrawing.Width, InspectionDrawing.Height));
            diagram = surface.gameObject.AddComponent<EvidenceDiagram>();
            surface.gameObject.AddComponent<CrtMeshEffect>();
            diagram.Pick = (x, y) =>
            {
                if (!Current) return;
                terminal.CancelInspectionTools();
                ExecutionResult result = runtime.InspectPart(x, y);
                if (!Current) return;
                if (drawing != view.Drawing) DrawFace();
                else { ReadSelection(); SignalSweep.Run(feedback.transform, .16f, false, true); }
                if (result.Success) terminal.BeginInspectionTools(runtime.InspectionTools());
            };
            diagram.Rotate = Rotate;
            diagram.Hover = ShowHint;
            hint = Label(18, 550, 715, 42, 19, TextAnchor.MiddleCenter);
            hint.color = new Color(0.53f, 0.8f, 0.64f);
            for (int i = 0; i < sides.Length; i++)
            {
                var side = (EvidenceSide)i;
                sides[i] = Control("Face" + side, 768 + i % 3 * 102, 86 + i / 3 * 52, 96, "",
                    () => { terminal.CancelInspectionTools(); view.Show(side); DrawFace(); });
            }
            Rule(768, 198, 300, 2);
            caption = Label(768, 208, 300, 38, 23);
            feedback = MonitorWidgets.ScrollText(transform, font, new Vector2(768, -256), new Vector2(300, 222));
            feedback.fontSize = 21;
            notes = (RectTransform)feedback.transform.parent;
            lowerRule = Rule(768, 492, 300, 2);
            reference = Label(768, 500, 300, 36, 20, TextAnchor.MiddleCenter);
            insert = Control("InsertPart", 768, 548, 300, "", () => Insert(view.ReferenceId));
        }

        private static void Fit(Text text, int size)
        {
            text.fontSize = size;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14; text.resizeTextMaxSize = size;
        }

        private void Insert(string id)
        {
            if (string.IsNullOrEmpty(id) || !runtime.CanLinkObject(id)) return;
            string name = runtime.KnownName(id);
            dismiss();
            terminal.TryInsertObjectReference(id, name);
        }

        private void Rotate(int horizontal, int vertical)
        {
            if (!Current) return;
            terminal.CancelInspectionTools();
            if (horizontal != 0) view.Turn(horizontal);
            else view.Tilt(vertical > 0);
            DrawFace();
        }

        internal void Show(KernelRuntime owner)
        {
            bool same = view == owner.ActiveInspection && gameObject.activeSelf;
            if (same && revision == owner.Revision && !owner.IsDayEnded) return;
            if (!owner.CanExamine(owner.ActiveInspection.Id)) { dismiss(); return; }
            revision = owner.Revision;
            if (same)
            {
                if (drawing != view.Drawing) DrawFace();
                else if (feedback.text != Observation) ReadSelection();
                else UpdateReference();
                return;
            }
            runtime = owner;
            view = runtime.ActiveInspection;
            ko = runtime.Language == CommandLocale.Korean;
            title.text = (ko ? "자료 조사   /   " : "EXAMINE   /   ") + view.Title;
            SetChoosingTool(false);
            close.GetComponentInChildren<Text>(true).text = ko ? "닫기" : "Close";
            insert.GetComponentInChildren<Text>(true).text = ko ? "명령창에 넣기" : "Insert in command";
            for (int i = 0; i < sides.Length; i++)
            {
                var side = (EvidenceSide)i;
                var button = sides[i];
                button.gameObject.SetActive(!view.Paper || side == EvidenceSide.Front || side == EvidenceSide.Back);
                button.GetComponentInChildren<Text>(true).text = (ko ? Korean : English)[i];
                var rect = (RectTransform)button.transform;
                rect.anchoredPosition = new Vector2(view.Paper ? 768 + i / 2 * 154 : 768 + i % 3 * 102,
                    view.Paper ? -110 : -86 - i / 3 * 52);
                rect.sizeDelta = new Vector2(view.Paper ? 146 : 96, 44);
            }
            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            DrawFace();
        }

        internal void SetChoosingTool(bool active)
        {
            choosingTool = active;
            // Keep the lower 220 pixels free for the kernel input and both suggestions.
            if (!active) transform.SetAsLastSibling();
            float scale = active ? 0.63f : 1;
            diagram.rectTransform.localScale = new Vector3(scale, scale, 1);
            diagram.rectTransform.anchoredPosition = new Vector2(16 + (1 - scale) * InspectionDrawing.Width / 2, -86);
            hint.gameObject.SetActive(!active);
            divider.sizeDelta = new Vector2(2, active ? 284 : 508);
            notes.sizeDelta = new Vector2(300, active ? 111 : 222);
            lowerRule.gameObject.SetActive(!active);
            reference.gameObject.SetActive(!active);
            original.GetComponentInChildren<Text>(true).text = active ? (ko ? "도구 선택 취소" : "Cancel tool") :
                (ko ? "원본 넣기" : "Insert original");
            if (view != null) ReadSelection();
        }

        internal void ShowError(string message) => feedback.text = message;

        private void DrawFace()
        {
            drawing = view.Drawing;
            diagram.Bind(view, font);
            SignalSweep.Run(diagram.transform, .22f, true);
            for (int i = 0; i < sides.Length; i++)
                sides[i].image.color = i == (int)view.Side ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            orientation.text = (ko ? Korean : English)[(int)view.Side];
            ShowHint(null);
            ReadSelection();
        }

        private void ShowHint(string name)
        {
            if (view == null) return;
            hint.text = !string.IsNullOrEmpty(name) ? name + (ko ? "   /   클릭해서 조사" : "   /   Click to examine") :
                ko ? (view.Paper ? "드래그 · 휠로 뒤집기" : "드래그 · 휠로 회전") + "     /     클릭으로 부위 조사" :
                "Drag or scroll to turn    /    Click to examine";
        }

        private string Observation => string.IsNullOrEmpty(view.Feedback) ?
            (ko ? "도면에서 조사할 부분을 선택하세요." : "Select a part of the drawing.") : view.Feedback;

        private void ReadSelection()
        {
            caption.text = string.IsNullOrEmpty(view.SelectionLabel) ? (ko ? "관찰 기록" : "Observation") : view.SelectionLabel;
            feedback.text = Observation;
            feedback.GetComponentInParent<ScrollRect>(true).StopMovement();
            feedback.rectTransform.anchoredPosition = Vector2.zero;
            UpdateReference();
        }

        private void UpdateReference()
        {
            bool linked = !string.IsNullOrEmpty(view.ReferenceId) && runtime.CanLinkObject(view.ReferenceId);
            reference.text = linked ? runtime.KnownName(view.ReferenceId) : "";
            insert.gameObject.SetActive(linked && !choosingTool);
        }
    }
}
