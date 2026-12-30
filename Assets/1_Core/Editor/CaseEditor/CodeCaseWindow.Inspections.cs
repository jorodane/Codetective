using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    internal static class InspectionPreview
    {
        internal static readonly string[] Names = { "앞면", "오른쪽", "뒷면", "왼쪽", "윗면", "아랫면" };
        internal static EvidenceSide Choose(EvidenceSide side, bool paper, float width)
        {
            if (paper)
                return GUILayout.Toolbar(side == EvidenceSide.Back ? 1 : 0, new[] { "앞면", "뒷면" }, GUILayout.MinWidth(0)) == 1
                    ? EvidenceSide.Back : EvidenceSide.Front;
            return (EvidenceSide)GUILayout.SelectionGrid((int)side, Names, width < 360 ? 3 : 6, EditorStyles.miniButton, GUILayout.MinWidth(0));
        }

        internal static Rect Draw(IReadOnlyList<FrameMark> drawing, float width, float maxHeight = 450)
        {
            float height = Mathf.Clamp((width - 8) * InspectionDrawing.Height / InspectionDrawing.Width, 56, maxHeight);
            Rect area = EditorGUILayout.GetControlRect(false, height, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            float scale = Mathf.Min(area.width / InspectionDrawing.Width, area.height / InspectionDrawing.Height);
            var frame = new Rect(0, 0, InspectionDrawing.Width * scale, InspectionDrawing.Height * scale) { center = area.center };
            if (Event.current.type != EventType.Repaint) return frame;
            EditorGUI.DrawRect(frame, new Color(0.023f, 0.055f, 0.036f));
            var label = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip,
                fontSize = Mathf.Max(8, Mathf.RoundToInt(21 * scale)) };
            var previous = Handles.color;
            foreach (var mark in drawing)
            {
                Handles.color = mark.faint ? new Color(0.29f, 0.57f, 0.39f) : new Color(0.59f, 0.94f, 0.69f);
                if (mark.kind == FrameStroke.Text)
                {
                    label.normal.textColor = Handles.color;
                    GUI.Label(Box(frame, mark.x, mark.y, mark.w, mark.h), mark.text, label);
                }
                else InspectionDrawing.Trace(mark, (x, y, u, v) =>
                    Handles.DrawLine(frame.min + new Vector2(x, y) * scale, frame.min + new Vector2(u, v) * scale));
            }
            Handles.color = previous;
            return frame;
        }

        internal static Rect Box(Rect frame, int x, int y, int w, int h)
        {
            float s = frame.width / InspectionDrawing.Width;
            return new Rect(frame.x + x * s, frame.y + y * s, w * s, h * s);
        }

        internal static void Highlight(Rect r, bool active)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color c = active ? new Color(1, 0.8f, 0.32f) : new Color(0.31f, 0.8f, 0.86f, 0.75f);
            EditorGUI.DrawRect(r, new Color(c.r, c.g, c.b, active ? 0.16f : 0.06f));
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 1, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - 1, r.y, 1, r.height), c);
        }
    }

    public sealed partial class CodeCaseWindow
    {
        private static readonly string[] Shapes = { "기본", "서류", "대장", "봉투", "전표", "상자", "열쇠", "문", "기록계",
            "손잡이", "일자 심", "십자 심", "일자드라이버", "십자드라이버", "직접 그리기" };
        private static readonly string[] Tools = { "부위", "선", "사각형", "타원", "글자" };
        private CaseObject diagramOwner;
        private EvidenceSide diagramSide;
        private int brush, drawingIndex, faceIndex;
        private Vector2Int diagramStart;
        private bool editDiagram;

        private string FaceName(InspectionFace face)
        {
            if (string.IsNullOrEmpty(face.after)) return "기본";
            return document.nodes.Find(n => n.kind == CaseNodeKind.Response &&
                CodeCaseCompiler.ReportFlag(document.id, n.id) == face.after)?.DisplayName ?? face.after;
        }

        private bool PartInUse(CaseObject item, InspectionPart part) => document.nodes.Any(node =>
            node.kind == CaseNodeKind.Command && node.command?.targetId == item.id && node.command.toolPartId == part.id ||
            node.kind == CaseNodeKind.Response && node.response?.partId == part.id && BranchPlan.Grant(node)?.command?.targetId == item.id);

        private static InspectionFace[] FaceStates(EvidenceLayout layout, EvidenceSide side) =>
            (layout.faces ?? Array.Empty<InspectionFace>()).Where(f => f.side == side && !string.IsNullOrEmpty(f.after))
                .Prepend(layout.Face(side) ?? new InspectionFace { side = side }).ToArray();

        private InspectionFace ChooseFaceState(CaseObject item, EvidenceLayout layout, EvidenceSide side)
        {
            var faces = layout.faces ?? Array.Empty<InspectionFace>();
            var states = FaceStates(layout, side);
            faceIndex = Mathf.Clamp(faceIndex, 0, states.Length - 1);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("도면 상태", GUILayout.Width(68));
                int selected = EditorGUILayout.Popup(faceIndex, states.Select(FaceName).ToArray(), GUILayout.MinWidth(0));
                if (faceIndex != selected) { faceIndex = selected; drawingIndex = 0; GUI.FocusControl(null); }
                var current = states[faceIndex];
                if (GUILayout.Button(new GUIContent("+", "응답이 도착하면 표시할 도면을 현재 상태에서 복사합니다."), EditorStyles.miniButton, GUILayout.Width(26)))
                {
                    var menu = new GenericMenu();
                    foreach (var node in document.nodes.Where(n => n.kind == CaseNodeKind.Response))
                    {
                        string signal = CodeCaseCompiler.ReportFlag(document.id, node.id);
                        if (states.Any(f => f.after == signal)) continue;
                        string group = string.IsNullOrWhiteSpace(node.phase) ? "" : node.phase.Replace('/', '·') + "/";
                        menu.AddItem(new GUIContent(group + node.DisplayName.Replace('/', '·')), false, () =>
                        {
                            var copy = JsonUtility.FromJson<InspectionFace>(JsonUtility.ToJson(current));
                            copy.after = signal;
                            foreach (var part in copy.parts ?? Array.Empty<InspectionPart>()) part.id = NewId("part");
                            Change("Add inspection state", () => { item.inspection = layout; layout.faces = faces.Append(copy).ToArray(); });
                            faceIndex = states.Length;
                            drawingIndex = 0;
                            Repaint();
                        });
                    }
                    if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("연결할 명령 응답이 없습니다."));
                    menu.ShowAsContext();
                }
                if (faceIndex == 0) return current;
                if (GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(26)))
                {
                    if (current.parts?.Any(p => PartInUse(item, p)) == true)
                        SetStatus("이 도면의 부위를 사용하는 명령이나 응답의 연결을 먼저 변경하세요.", MessageType.Warning);
                    else
                    {
                        Change("Remove inspection state", () => layout.faces = faces.Where(f => f != current).ToArray());
                        faceIndex = drawingIndex = 0;
                        return null;
                    }
                }
            }
            var face = states[faceIndex];
            FieldSignal("전환할 때", face.after, signal =>
            {
                if (string.IsNullOrEmpty(signal) || states.Any(f => f.after == signal))
                    SetStatus("같은 면에 두 상태가 같은 응답을 사용할 수 없습니다.", MessageType.Warning);
                else face.after = signal;
            });
            if (states.Length > 2)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("여러 조건을 충족하면 아래 상태가 우선입니다.", EditorStyles.wordWrappedMiniLabel);
                    void Move(int step)
                    {
                        int i = Array.IndexOf(faces, face), j = Array.IndexOf(faces, states[faceIndex + step]);
                        Change("Move inspection state", () => (faces[i], faces[j]) = (faces[j], faces[i]));
                        faceIndex += step;
                    }
                    if (faceIndex > 1 && GUILayout.Button("↑", GUILayout.Width(26))) Move(-1);
                    if (faceIndex < states.Length - 1 && GUILayout.Button("↓", GUILayout.Width(26))) Move(1);
                }
            }
            return face;
        }

        private void PreviewFace(Rect area, InspectionPart[] parts)
        {
            Event input = Event.current;
            var cursor = Rect.PointToNormalized(area, input.mousePosition);
            InspectionPart hit = area.Contains(input.mousePosition) ? parts
                .Where(p => p.Contains(cursor.x * InspectionDrawing.Width, cursor.y * InspectionDrawing.Height))
                .OrderBy(p => p.w * p.h).FirstOrDefault() : null;
            if (hit != null)
                InspectionPreview.Highlight(InspectionPreview.Box(area, hit.x, hit.y, hit.w, hit.h), true);
            if (input.type == EventType.MouseDown && input.button == 0 && area.Contains(input.mousePosition))
            {
                materialFeedback = hit == null ? "이 부분에서 더 확인할 사항은 없습니다." :
                    BranchPlan.Text(hit.labelKey, hit.label) + "   " + BranchPlan.Text(hit.noteKey, hit.note);
                input.Use();
                Repaint();
            }
            EditorGUILayout.LabelField(materialFeedback, EditorStyles.wordWrappedLabel);
        }

        private void DrawInspection(CaseObject item, bool paper, Rect? workspace = null)
        {
            if (diagramOwner != item)
            {
                diagramOwner = item;
                diagramSide = EvidenceSide.Front;
                faceIndex = drawingIndex = brush = 0;
                editDiagram = item.inspection?.faces?.Length > 0;
            }
            var layout = item.inspection ?? new EvidenceLayout();
            bool main = workspace.HasValue;
            bool canvas = main || materialView != MaterialView.Drawing;
            float width = workspace?.width ?? inspectorContentWidth;
            if (!main)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var shape = (EvidenceShape)EditorGUILayout.Popup("조사 도면", (int)layout.shape, Shapes, GUILayout.MinWidth(0));
                    if (shape != layout.shape) Change("Set inspection drawing", () => { item.inspection = layout; layout.shape = shape; });
                    if (canvas) editDiagram = GUILayout.Toggle(editDiagram, "면 편집", EditorStyles.miniButton, GUILayout.Width(60));
                }
                if (canvas && !editDiagram) return;
            }
            if (canvas)
            {
                var side = InspectionPreview.Choose(diagramSide, paper, width);
                if (side != diagramSide)
                {
                    diagramSide = side; faceIndex = drawingIndex = 0; materialFeedback = ""; GUI.FocusControl(null);
                }
            }
            InspectionFace face;
            if (main)
            {
                var states = FaceStates(layout, diagramSide);
                faceIndex = Mathf.Clamp(faceIndex, 0, states.Length - 1);
                if (materialPreview && states.Length > 1)
                {
                    int state = EditorGUILayout.Popup(faceIndex, states.Select(FaceName).ToArray(), GUILayout.MinWidth(0));
                    if (state != faceIndex) { faceIndex = state; drawingIndex = 0; materialFeedback = ""; }
                }
                face = states[faceIndex];
            }
            else face = ChooseFaceState(item, layout, diagramSide);
            if (face == null) return;
            var parts = face.parts ?? Array.Empty<InspectionPart>();
            var marks = face.marks ?? Array.Empty<FrameMark>();
            void Edit(Action edit)
            {
                Change("Edit inspection face", () =>
                {
                    item.inspection = layout;
                    if (layout.faces == null || !layout.faces.Contains(face))
                        layout.faces = (layout.faces ?? Array.Empty<InspectionFace>()).Append(face).ToArray();
                    edit();
                });
            }
            if (!main)
            {
                bool blank = EditorGUILayout.Toggle("이 면의 기본선 숨기기", face.blank);
                if (blank != face.blank) Edit(() => face.blank = blank);
            }
            if (canvas && !(main && materialPreview))
            {
                int next = GUILayout.Toolbar(brush, Tools, GUILayout.MinWidth(0));
                if (next != brush) { brush = next; drawingIndex = 0; GUI.FocusControl(null); }
            }
            var strokes = marks.Where(m => (int)m.kind == brush - 1).ToArray();
            int count = brush == 0 ? parts.Length : strokes.Length;
            drawingIndex = Mathf.Clamp(drawingIndex, 0, Math.Max(0, count - 1));
            InspectionPart part = brush == 0 && count > 0 ? parts[drawingIndex] : null;
            FrameMark mark = brush > 0 && count > 0 ? strokes[drawingIndex] : null;
            void Add(int x, int y, int w, int h)
            {
                Edit(() =>
                {
                    if (brush == 0)
                        face.parts = parts.Append(new InspectionPart { id = NewId("part"), label = "부위 " + (count + 1),
                            x = x, y = y, w = w, h = h }).ToArray();
                    else face.marks = marks.Append(new FrameMark { kind = (FrameStroke)(brush - 1),
                        x = x, y = y, w = w, h = h, text = brush == 4 ? "표기" : "" }).ToArray();
                });
                drawingIndex = count;
                GUI.FocusControl(null);
            }
            if (canvas)
            {
                Rect area = InspectionPreview.Draw(InspectionDrawing.Create(layout, paper, diagramSide, BranchPlan.Label(item.id),
                    BranchPlan.Text, face), width, main ? workspace.Value.height - (materialPreview ? 114 : 84) : 450);
                if (main && materialPreview) { PreviewFace(area, parts); return; }
                if (brush == 0)
                    foreach (var p in parts)
                        InspectionPreview.Highlight(InspectionPreview.Box(area, p.x, p.y, p.w, p.h), p == part);
                if (mark != null)
                    InspectionPreview.Highlight(InspectionPreview.Box(area, Math.Min(mark.x, mark.x + mark.w), Math.Min(mark.y, mark.y + mark.h),
                        Math.Max(4, Math.Abs(mark.w)), Math.Max(4, Math.Abs(mark.h))), true);

                if (UsesActionFlow && !IsStandaloneGraph && inspectorPointerVisible && Event.current.type == EventType.ContextClick &&
                    area.Contains(Event.current.mousePosition))
                {
                    Vector2 point = Rect.PointToNormalized(area, Event.current.mousePosition);
                    var hit = parts.Where(p => p.Contains(point.x * InspectionDrawing.Width, point.y * InspectionDrawing.Height))
                        .OrderBy(p => p.w * p.h).FirstOrDefault();
                    if (hit != null)
                    {
                        brush = 0;
                        drawingIndex = Array.IndexOf(parts, hit);
                        ShowPartMenu(item, hit);
                        Event.current.Use();
                        Repaint();
                        return;
                    }
                }
                if (DrawFrameGesture(area, parts, Add)) return;
                if (main) return;
            }
            EditorGUILayout.LabelField("드래그로 추가합니다. 겹친 부위는 작은 영역부터 판독합니다.", EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (count > 0)
                {
                    var labels = brush == 0 ? parts.Select((p, i) => (i + 1) + "  " + BranchPlan.Text(p.labelKey, p.label)).ToArray()
                        : strokes.Select((m, i) => Tools[brush] + " " + (i + 1) + "  " + m.text).ToArray();
                    int selected = EditorGUILayout.Popup(drawingIndex, labels, GUILayout.MinWidth(0));
                    if (selected != drawingIndex) { drawingIndex = selected; GUI.FocusControl(null); return; }
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label(count.ToString(), EditorStyles.miniLabel);
                if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(26))) { Add(300, 205, 120, brush == 1 ? 0 : 40); return; }
                if (count > 0 && GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(26)))
                {
                    if (part != null && PartInUse(item, part))
                    {
                        SetStatus("이 부위를 사용하는 명령이나 응답에서 먼저 다른 부위를 지정하세요.", MessageType.Warning);
                        return;
                    }
                    Edit(() =>
                    {
                        if (part != null) face.parts = parts.Where(p => p != part).ToArray();
                        else face.marks = marks.Where(m => m != mark).ToArray();
                    });
                    drawingIndex = Math.Max(0, drawingIndex - 1);
                    return;
                }
            }
            if (count == 0) return;
            EditorGUI.BeginChangeCheck();
            int x, y, w, h;
            using (new EditorGUILayout.HorizontalScope())
            {
                int Number(string name, int n)
                {
                    GUILayout.Label(name, EditorStyles.miniLabel, GUILayout.Width(13));
                    return EditorGUILayout.IntField(n, GUILayout.MinWidth(0));
                }
                x = Mathf.Clamp(Number("X", part?.x ?? mark.x), 0, 719);
                y = Mathf.Clamp(Number("Y", part?.y ?? mark.y), 0, 449);
                w = Mathf.Clamp(Number("W", part?.w ?? mark.w), brush == 1 ? -x : 1, 720 - x);
                h = Mathf.Clamp(Number("H", part?.h ?? mark.h), brush == 1 ? -y : 1, 450 - y);
            }
            if (EditorGUI.EndChangeCheck() && (w != 0 || h != 0))
                Edit(() =>
                {
                    if (part != null) { part.x = x; part.y = y; part.w = w; part.h = h; }
                    else { mark.x = x; mark.y = y; mark.w = w; mark.h = h; }
                });
            if (mark != null)
            {
                bool dim = EditorGUILayout.Toggle("옅은 선", mark.faint);
                if (dim != mark.faint) Edit(() => mark.faint = dim);
                if (mark.kind != FrameStroke.Text) return;
                string text = EditorGUILayout.TextField("표기", mark.text ?? "");
                string key = EditorGUILayout.TextField("번역 키", mark.textKey ?? "");
                if (text != (mark.text ?? "") || key != (mark.textKey ?? "")) Edit(() => { mark.text = text; mark.textKey = key; });
                return;
            }
            EditorGUI.BeginChangeCheck();
            string label = EditorGUILayout.TextField("부위 이름", part.label ?? "");
            string labelKey = EditorGUILayout.TextField("이름 번역 키", part.labelKey ?? "");
            string note = EditorGUILayout.TextArea(part.note ?? "", WrappedTextArea, GUILayout.MinHeight(36), GUILayout.MinWidth(0));
            string noteKey = EditorGUILayout.TextField("설명 번역 키", part.noteKey ?? "");
            if (EditorGUI.EndChangeCheck())
                Edit(() => { part.label = label; part.labelKey = labelKey; part.note = note; part.noteKey = noteKey; });
            bool present = EditorGUILayout.Toggle("현장 Thread 필요", part.requiresPresence);
            if (present != part.requiresPresence) Edit(() => part.requiresPresence = present);
            DrawObjectPicker(part.referenceId, "연결 없음", new Parameter("reference", DataKind.Any),
                target => Edit(() => part.referenceId = target?.id ?? ""), true, "명령창에 넣을 자료");
            if (UsesActionFlow && !IsStandaloneGraph &&
                GUILayout.Button(new GUIContent("이 부위에서 행동 만들기 · 연결 보기", "도면의 부위를 우클릭해도 열립니다."), WrappedButton))
                ShowPartMenu(item, part);
        }

        private bool DrawFrameGesture(Rect frame, InspectionPart[] parts, Action<int, int, int, int> add)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive, frame);
            Event e = Event.current;
            Vector2 p = Rect.PointToNormalized(frame, e.mousePosition);
            var end = new Vector2Int(Mathf.RoundToInt(p.x * InspectionDrawing.Width), Mathf.RoundToInt(p.y * InspectionDrawing.Height));
            if (e.type == EventType.MouseDown && e.button == 0 && inspectorPointerVisible && frame.Contains(e.mousePosition))
            {
                GUIUtility.hotControl = control;
                diagramStart = end;
                e.Use();
            }
            if (GUIUtility.hotControl != control) return false;
            Vector2Int delta = end - diagramStart;
            Vector2Int top = Vector2Int.Min(end, diagramStart);
            int w = Math.Abs(delta.x), h = Math.Abs(delta.y);
            InspectionPreview.Highlight(InspectionPreview.Box(frame, top.x, top.y, Math.Max(w, 2), Math.Max(h, 2)), true);
            if (e.type == EventType.MouseDrag) { e.Use(); Repaint(); }
            if (e.type != EventType.MouseUp) return false;
            GUIUtility.hotControl = 0;
            if (brush == 1 && w + h > 4) add(diagramStart.x, diagramStart.y, delta.x, delta.y);
            else if (w >= 4 && h >= 4) add(top.x, top.y, w, h);
            else if (brush == 0)
            {
                var hit = parts.Where(part => part.Contains(end.x, end.y)).OrderBy(part => part.w * part.h).FirstOrDefault();
                if (hit != null) drawingIndex = Array.IndexOf(parts, hit);
            }
            e.Use(); Repaint();
            return true;
        }

        private void DrawInspectionResponse(SerializedProperty property, string target, bool tool = false)
        {
            var item = document.objects.Find(o => o.id == target);
            var options = (item?.inspection?.faces ?? Array.Empty<InspectionFace>()).SelectMany(face =>
                (face.parts ?? Array.Empty<InspectionPart>()).Select(part => (face, part))).ToArray();
            if (options.Length == 0)
            {
                if (!tool || !string.IsNullOrEmpty(property.stringValue))
                    EditorGUILayout.HelpBox("자료에서 면 편집을 열고 조사할 부위를 먼저 그려 주세요.", MessageType.Info);
                return;
            }
            int i = Array.FindIndex(options, entry => entry.part.id == property.stringValue);
            var titles = options.Select(entry => InspectionPreview.Names[(int)entry.face.side] + " · " + FaceName(entry.face) + " · " +
                BranchPlan.Text(entry.part.labelKey, entry.part.label)).Prepend(tool ? "대상 전체" : "부위 선택").ToArray();
            int next = EditorGUILayout.Popup(tool ? "사용 부위" : "조사 부위", i + 1, titles) - 1;
            if (next != i) property.stringValue = next < 0 ? "" : options[next].part.id;
            if (next < 0) return;
            var chosen = options[next];
            var frame = InspectionPreview.Draw(InspectionDrawing.Create(item.inspection,
                BranchPlan.Schema(target).Kind == DataKind.Document, chosen.face.side, BranchPlan.Label(target), BranchPlan.Text, chosen.face), inspectorContentWidth);
            var p = chosen.part;
            InspectionPreview.Highlight(InspectionPreview.Box(frame, p.x, p.y, p.w, p.h), true);
        }
    }
}
