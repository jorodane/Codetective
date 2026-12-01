using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private static readonly Vector2 NodeSize = new Vector2(224, 72);
        private static readonly Color CanvasColor = new Color(0.105f, 0.14f, 0.17f);
        private static readonly Color NodeColor = new Color(0.17f, 0.21f, 0.25f);
        private const float MinimumZoom = 0.16f;
        [SerializeField] private Vector2 pan = new Vector2(36, 36);
        [SerializeField] private float zoom = 1;
        private Vector2 canvasSize;
        private string connecting = "", dragging = "";
        private bool panning, frameGraph, focusEntry, canvasFocused, selecting, extendSelection, moved, collapseOnClick;
        private Vector2 selectionStart;
        private Rect selectionBox;
        private readonly List<(CaseNode source, CaseCommand command, string[] arguments, Rect rect)> suggestions =
            new List<(CaseNode, CaseCommand, string[], Rect)>();
        private GUIStyle nodeHeading, nodeSubtitle;

        private void DrawCanvas(Rect area)
        {
            canvasSize = area.size;
            if (frameGraph) FrameGraph();
            if (focusEntry && document.EntryMail is CaseNode mail)
            {
                focusEntry = false;
                zoom = 0.82f;
                pan = new Vector2(30, Mathf.Max(35, canvasSize.y * 0.28f)) - new Vector2(mail.x, mail.y) * zoom;
            }
            if (Event.current.type == EventType.MouseDown)
                canvasFocused = area.Contains(Event.current.mousePosition);
            GUI.BeginGroup(area);
            Rect local = new Rect(Vector2.zero, area.size);
            EditorGUI.DrawRect(local, CanvasColor);
            Event input = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (input.type == EventType.Repaint)
            {
                PrepareNodeStyles();
                DrawGrid(local);
                CollectSuggestions(local);
                DrawWires(input.mousePosition);
                foreach (var suggestion in suggestions) DrawSuggestion(suggestion.source, suggestion.command, suggestion.arguments, suggestion.rect);
                foreach (CaseNode node in document.nodes.Where(node => node != null)) DrawNode(node);
                if (selecting)
                {
                    EditorGUI.DrawRect(selectionBox, new Color(0.29f, 0.63f, 0.79f, 0.16f));
                    DrawBorder(selectionBox, new Color(0.43f, 0.72f, 0.85f));
                }
                if (document.nodes.Count == 0)
                    GUI.Label(new Rect(24, 25, local.width - 48, 24), "우클릭으로 명령이나 조건을 추가하세요.", EditorStyles.label);
            }
            HandleCanvas(input, local, control);
            GUI.EndGroup();
        }

        private void PrepareNodeStyles()
        {
            if (nodeHeading == null || nodeSubtitle == null)
            {
                nodeHeading = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
                nodeSubtitle = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
                nodeHeading.normal.textColor = new Color(0.88f, 0.93f, 0.94f);
                nodeSubtitle.normal.textColor = new Color(0.67f, 0.75f, 0.78f);
            }
            nodeHeading.fontSize = Mathf.Max(8, Mathf.RoundToInt(15 * zoom));
            nodeSubtitle.fontSize = Mathf.Max(7, Mathf.RoundToInt(11 * zoom));
        }

        private void DrawGrid(Rect area)
        {
            const float spacing = 32;
            Color grid = new Color(0.26f, 0.34f, 0.40f, 0.28f);
            float step = spacing * zoom;
            for (float x = Mathf.Repeat(pan.x, step); x < area.width; x += step)
                EditorGUI.DrawRect(new Rect(x, 0, 1, area.height), grid);
            for (float y = Mathf.Repeat(pan.y, step); y < area.height; y += step)
                EditorGUI.DrawRect(new Rect(0, y, area.width, 1), grid);
        }

        private void DrawWires(Vector2 pointer)
        {
            Handles.BeginGUI();
            foreach (CaseLink wire in document.links.Where(wire => wire != null))
            {
                CaseNode source = Node(wire.from), target = Node(wire.to);
                if (source == null || target == null) continue;
                Color color = source.kind == CaseNodeKind.Command ? Tint(CaseNodeKind.Command) : Tint(source.kind);
                if (!selectedNodes.Contains(wire.from) && !selectedNodes.Contains(wire.to)) color.a = 0.62f;
                Wire(Output(NodeRect(source)).center, Input(NodeRect(target)).center, color);
            }
            Color pendingColor = Tint(CaseNodeKind.Response);
            pendingColor.a = 0.42f;
            foreach (var suggestion in suggestions)
            {
                Wire(Output(NodeRect(suggestion.source)).center, Input(suggestion.rect).center, pendingColor);
                if (UsesActionFlow) continue;
                Color information = Tint(CaseNodeKind.Information);
                information.a = 0.25f;
                foreach (string id in suggestion.arguments.Distinct(StringComparer.Ordinal))
                    if (InformationNode(id) is CaseNode prerequisite)
                        Wire(Output(NodeRect(prerequisite)).center, Input(suggestion.rect).center, information);
            }
            CaseNode pending = Node(connecting);
            if (pending != null) Wire(Output(NodeRect(pending)).center, pointer, Tint(pending.kind));
            Handles.EndGUI();
        }

        private static void Wire(Vector2 start, Vector2 end, Color color)
        {
            float curve = Mathf.Max(48, Mathf.Abs(end.x - start.x) * 0.48f);
            Handles.DrawBezier(start, end, start + Vector2.right * curve, end - Vector2.right * curve, color, null, 2.5f);
        }

        private void DrawNode(CaseNode node)
        {
            Rect rect = NodeRect(node);
            Color accent = Tint(node.kind);
            bool selected = selectedNodes.Contains(node.id) || selecting && selectionBox.Overlaps(rect);
            if (selected) EditorGUI.DrawRect(new Rect(rect.x - 2, rect.y - 2, rect.width + 4, rect.height + 4), accent);
            EditorGUI.DrawRect(rect, NodeColor);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 3), accent);
            string heading = UsesActionFlow && node.kind == CaseNodeKind.Command ? CallCaption(node, node.command.argumentIds) : node.DisplayName;
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 9 * zoom, rect.width - 26 * zoom, 25 * zoom), heading, nodeHeading);
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 37 * zoom, rect.width - 26 * zoom, 21 * zoom), NodeSubtitle(node), nodeSubtitle);
            if (HasInput(node)) EditorGUI.DrawRect(Input(rect), accent);
            if (HasOutput(node)) EditorGUI.DrawRect(Output(rect), connecting == node.id ? Color.white : accent);
        }

        private string NodeSubtitle(CaseNode node)
        {
            if (node.kind == CaseNodeKind.Command && node.command != null)
            {
                if (UsesActionFlow) return "명령 실행";
                if (UsesMailGraph)
                    return "권한 해금 · " + GrantCaption(node);
                string signature = node.command.targetId + "." + node.command.code + "()";
                return string.IsNullOrEmpty(node.command.targetId) ? "명령 · 대상 선택" : signature;
            }
            if (node.kind == CaseNodeKind.Mail) return "시작 · " + node.mail.subject;
            if (node.kind == CaseNodeKind.MailChoice) return "메일 버튼";
            if (node.kind == CaseNodeKind.Conversation) return "대화 시작 · " +
                (string.IsNullOrEmpty(node.contactId) ? "인물 선택" : BranchPlan.Label(node.contactId));
            if (node.kind == CaseNodeKind.Dialogue) return ObjectReferenceText.PlainText(node.dialogue?.text).Split('\n')[0];
            if (node.kind == CaseNodeKind.Information)
                return "획득 자료 · " + (BranchPlan.Schema(node.informationId)?.NameFor(CommandLocale.Korean) ?? node.informationId);
            if (node.kind == CaseNodeKind.Response && UsesMailGraph && BranchPlan.Grant(node) is CaseNode grant)
                return (preview != null && preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, node.id)) ? "✓ " : "") +
                    CallCaption(grant, UsesActionFlow ? grant.command.argumentIds : node.response.argumentIds);
            if (node.kind == CaseNodeKind.Response && preview != null && preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, node.id)))
                return "보고 수신됨 · 우선순위 " + node.priority;
            return node.kind == CaseNodeKind.Response ? "실행안 · 우선순위 " + node.priority : KindName(node.kind);
        }

        private void HandleCanvas(Event input, Rect bounds, int control)
        {
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Delete && canvasFocused && !EditorGUIUtility.editingTextField)
            {
                if (selectedNodes.Count > 0) { DeleteSelection(); input.Use(); }
                return;
            }
            if (input.type == EventType.MouseUp)
            {
                if (input.button == 0 && selecting)
                {
                    if (!extendSelection) ClearSelection();
                    if (moved)
                        foreach (CaseNode node in document.nodes.Where(node => node != null && selectionBox.Overlaps(NodeRect(node))))
                            if (!selectedNodes.Contains(node.id)) selectedNodes.Add(node.id);
                    selectedNode = selectedNodes.LastOrDefault() ?? "";
                    if (selectedNodes.Count > 0)
                    {
                        tab = 1;
                        inspectorScroll = Vector2.zero;
                        branchPage = 0;
                    }
                    selecting = false;
                    input.Use();
                    Repaint();
                }
                if (input.button == 0 && collapseOnClick && !moved && Node(dragging) is CaseNode clicked) SelectNode(clicked);
                dragging = "";
                collapseOnClick = false;
                panning = false;
                if (GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
                if (input.button == 0 && !string.IsNullOrEmpty(connecting) && bounds.Contains(input.mousePosition))
                {
                    CaseNode destination = Hit(input.mousePosition, Input, HasInput);
                    if (destination != null) { Connect(destination); input.Use(); }
                }
                return;
            }
            if (input.type == EventType.MouseDrag && (panning || selecting || !string.IsNullOrEmpty(dragging)))
            {
                if (panning) pan += input.delta;
                else if (selecting)
                {
                    Vector2 point = input.mousePosition;
                    selectionBox = Rect.MinMaxRect(Mathf.Min(selectionStart.x, point.x), Mathf.Min(selectionStart.y, point.y),
                        Mathf.Max(selectionStart.x, point.x), Mathf.Max(selectionStart.y, point.y));
                }
                else
                {
                    if (!moved) Undo.RegisterCompleteObjectUndo(this, "Move case nodes");
                    foreach (CaseNode node in document.nodes.Where(node => node != null && selectedNodes.Contains(node.id)))
                    {
                        node.x += input.delta.x / zoom;
                        node.y += input.delta.y / zoom;
                    }
                    Edited(false);
                }
                moved = true;
                input.Use();
                Repaint();
                return;
            }
            if (!bounds.Contains(input.mousePosition)) return;

            if ((input.type == EventType.MouseMove && suggestions.Count > 0) ||
                (input.type == EventType.MouseDrag && !string.IsNullOrEmpty(connecting))) Repaint();
            else if (input.type == EventType.ScrollWheel)
            {
                Vector2 target = GraphPoint(input.mousePosition);
                zoom = Mathf.Clamp(zoom * Mathf.Pow(1.10f, -input.delta.y), MinimumZoom, 1.65f);
                pan = input.mousePosition - target * zoom;
                input.Use();
                Repaint();
            }
            else if (input.type == EventType.ContextClick)
            {
                Vector2 at = GraphPoint(input.mousePosition);
                CaseNode clicked = Hit(input.mousePosition, rect => rect, node => true);
                if (clicked != null && !selectedNodes.Contains(clicked.id)) SelectNode(clicked);
                ShowNodeMenu(at, clicked);
                input.Use();
            }
            else if (input.type == EventType.MouseDown)
            {
                if (input.button == 2 || (input.button == 0 && input.alt))
                {
                    panning = true;
                    GUIUtility.hotControl = control;
                    input.Use();
                    return;
                }
                if (input.button != 0) return;

                moved = false;
                collapseOnClick = false;
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
                CaseNode destination = Hit(input.mousePosition, Input, HasInput);
                if (destination != null && !string.IsNullOrEmpty(connecting)) Connect(destination);
                else if (Hit(input.mousePosition, Output, HasOutput) is CaseNode source)
                {
                    connecting = source.id;
                    SelectNode(source);
                    GUIUtility.hotControl = control;
                }
                else if (Hit(input.mousePosition, rect => rect, node => true) is CaseNode node)
                {
                    connecting = "";
                    if (input.shift && selectedNodes.Remove(node.id))
                        selectedNode = selectedNodes.LastOrDefault() ?? "";
                    else
                    {
                        collapseOnClick = !input.shift && selectedNodes.Count > 1 && selectedNodes.Contains(node.id);
                        if (!selectedNodes.Contains(node.id) && !input.shift) ClearSelection();
                        FocusNode(node);
                        dragging = node.id;
                        GUIUtility.hotControl = control;
                    }
                }
                else if (suggestions.LastOrDefault(suggestion => suggestion.rect.Contains(input.mousePosition)) is var suggestion && suggestion.source != null)
                {
                    connecting = "";
                    Vector2 at = GraphPoint(suggestion.rect.position);
                    if (suggestion.command != null) CreateCommandBranch(suggestion.source, suggestion.command, at);
                    else CreateCall(suggestion.source, suggestion.arguments, at);
                }
                else
                {
                    connecting = "";
                    selecting = true;
                    extendSelection = input.shift;
                    selectionStart = input.mousePosition;
                    selectionBox = new Rect(selectionStart, Vector2.zero);
                    GUIUtility.hotControl = control;
                }
                input.Use();
                Repaint();
            }
        }

        private CaseNode Hit(Vector2 point, Func<Rect, Rect> zone, Func<CaseNode, bool> eligible) =>
            document.nodes.LastOrDefault(node => node != null && eligible(node) && zone(NodeRect(node)).Contains(point));
        private Rect NodeRect(CaseNode node) => new Rect(pan + new Vector2(node.x, node.y) * zoom, NodeSize * zoom);
        private Vector2 GraphPoint(Vector2 point) => (point - pan) / zoom;
        private static Rect Input(Rect rect) => new Rect(rect.x - 5, rect.center.y - 5, 10, 10);
        private static Rect Output(Rect rect) => new Rect(rect.xMax - 5, rect.center.y - 5, 10, 10);
        private static bool HasInput(CaseNode node) => node.kind != CaseNodeKind.Condition && node.kind != CaseNodeKind.Mail;
        private static bool HasOutput(CaseNode node) => node.kind != CaseNodeKind.Outcome;

        private void Connect(CaseNode destination)
        {
            CaseNode source = Node(connecting);
            connecting = "";
            if (!CodeCaseCompiler.CanConnect(source, destination))
            {
                SetStatus("이 포트에는 연결할 수 없습니다.", MessageType.Warning);
                return;
            }
            if (document.links.Any(link => link != null && link.from == source.id && link.to == destination.id)) return;
            if (source.kind == CaseNodeKind.Command && document.links.Any(link => link != null && link.to == destination.id && Node(link.from)?.kind == CaseNodeKind.Command))
            {
                SetStatus("이 실행안에는 이미 명령이 연결되어 있습니다.", MessageType.Warning);
                return;
            }
            if ((destination.kind == CaseNodeKind.Conversation || destination.kind == CaseNodeKind.Dialogue || destination.kind == CaseNodeKind.MailChoice) &&
                (document.links.Any(link => link?.to == destination.id) ||
                    document.links.Any(link => link?.from == source.id && Node(link.to)?.kind == destination.kind) && destination.kind != CaseNodeKind.MailChoice))
            {
                SetStatus("메일 선택지와 대화의 진행 순서를 확인하세요. 이미 연결된 선이 있습니다.", MessageType.Warning);
                return;
            }

            Change("Connect case nodes", () => document.links.Add(new CaseLink { from = source.id, to = destination.id }));
            SelectNode(destination);
        }

        private void FrameGraph()
        {
            frameGraph = false;
            CaseNode[] nodes = document.nodes.Where(node => node != null && !float.IsNaN(node.x) && !float.IsNaN(node.y) &&
                !float.IsInfinity(node.x) && !float.IsInfinity(node.y)).ToArray();
            if (nodes.Length == 0) { pan = new Vector2(36, 36); zoom = 1; return; }
            Vector2 minimum = new Vector2(nodes.Min(node => node.x), nodes.Min(node => node.y));
            Vector2 maximum = new Vector2(nodes.Max(node => node.x), nodes.Max(node => node.y)) + NodeSize;
            Vector2 extent = maximum - minimum;
            zoom = Mathf.Clamp(Mathf.Min((canvasSize.x - 65) / extent.x, (canvasSize.y - 65) / extent.y), MinimumZoom, 1.10f);
            pan = canvasSize * 0.5f - (minimum + extent * 0.5f) * zoom;
        }

        private void ShowNodeMenu(Vector2 at, CaseNode clicked)
        {
            var menu = new GenericMenu();
            foreach (CaseNodeKind kind in Enum.GetValues(typeof(CaseNodeKind)))
            {
                if (kind == CaseNodeKind.Mail || kind == CaseNodeKind.Information || kind >= CaseNodeKind.MailChoice ||
                    UsesMailGraph && (kind == CaseNodeKind.Command || kind == CaseNodeKind.Response)) continue;
                CaseNodeKind choice = kind;
                menu.AddItem(new GUIContent(KindName(choice) + " 추가"), false, () => AddNode(choice, at));
            }
            if (UsesMailGraph && clicked != null)
            {
                if (!UsesActionFlow && CanGrantAt(clicked)) AddGrantMenuItems(menu, clicked, at + new Vector2(NodeSize.x + 76, 0));
                if (UsesActionFlow)
                {
                    CaseNodeKind? next = clicked.kind == CaseNodeKind.Mail ? CaseNodeKind.MailChoice :
                        clicked.kind == CaseNodeKind.MailChoice ? CaseNodeKind.Conversation :
                        clicked.kind == CaseNodeKind.Conversation || clicked.kind == CaseNodeKind.Dialogue ? CaseNodeKind.Dialogue : (CaseNodeKind?)null;
                    if (next.HasValue && (next.Value == CaseNodeKind.MailChoice || !BranchPlan.Children(clicked).Any(child => child.kind == next.Value)))
                        menu.AddItem(new GUIContent(KindName(next.Value) + " 연결"), false, () => AddNode(next.Value, FreePosition(NextColumn(clicked)), clicked));
                }
                if (CanOutputInformation(clicked)) AddInformationMenuItems(menu, clicked);
            }
            if (selectedNodes.Any(id => Node(id)?.kind != CaseNodeKind.Mail))
                menu.AddItem(new GUIContent("선택 삭제"), false, DeleteSelection);
            menu.ShowAsContext();
        }

        private void AddNode(CaseNodeKind kind, Vector2 at, CaseNode unlockFrom = null)
        {
            CaseNode parent = Node(selectedNode);
            var node = new CaseNode { id = NewId("node"), title = KindName(kind), x = at.x, y = at.y, kind = kind };
            if (kind == CaseNodeKind.Command)
            {
                node.command.targetId = selectedObject;
                node.command.code = "investigate";
            }
            Change("Add case node", () =>
            {
                document.nodes.Add(node);
                if (CodeCaseCompiler.CanConnect(unlockFrom, node))
                    document.links.Add(new CaseLink { from = unlockFrom.id, to = node.id });
                if (kind == CaseNodeKind.Response && parent?.kind == CaseNodeKind.Command)
                    document.links.Add(new CaseLink { from = parent.id, to = node.id });
                if (kind == CaseNodeKind.Command)
                {
                    var response = new CaseNode { id = NewId("node"), kind = CaseNodeKind.Response,
                        title = "기본 실행안", x = at.x + NodeSize.x + 80, y = at.y };
                    document.nodes.Add(response);
                    document.links.Add(new CaseLink { from = node.id, to = response.id });
                }
            });
            SelectNode(node);
        }

        private void SelectNode(CaseNode node)
        {
            ClearSelection();
            FocusNode(node);
            if (canvasSize.x <= 0 || canvasSize.y <= 0) return;
            Rect rect = NodeRect(node);
            if (!new Rect(Vector2.zero, canvasSize).Overlaps(rect))
                pan += canvasSize * 0.5f - rect.center;
        }

        private void FocusNode(CaseNode node)
        {
            if (!selectedNodes.Contains(node.id)) selectedNodes.Add(node.id);
            selectedNode = node.id;
            branchPage = 0;
            tab = 1;
            inspectorScroll = Vector2.zero;
        }

        private void ClearSelection()
        {
            selectedNode = "";
            selectedNodes.Clear();
        }

        private void DeleteSelection()
        {
            var deleting = new HashSet<string>(selectedNodes.Where(id => Node(id) is CaseNode node && node.kind != CaseNodeKind.Mail), StringComparer.Ordinal);
            if (deleting.Count == 0) return;
            Change("Delete case nodes", () =>
            {
                document.nodes.RemoveAll(node => node != null && deleting.Contains(node.id));
                document.links.RemoveAll(link => link != null && (deleting.Contains(link.from) || deleting.Contains(link.to)));
                selectedNodes.RemoveAll(deleting.Contains);
                selectedNode = selectedNodes.LastOrDefault() ?? "";
                connecting = "";
            });
        }

        private static void DrawBorder(Rect rect, Color color)
        {
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1, rect.width, 1), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1, rect.y, 1, rect.height), color);
        }

        private static string KindName(CaseNodeKind kind)
        {
            switch (kind)
            {
                case CaseNodeKind.Command: return "명령";
                case CaseNodeKind.Response: return "실행안";
                case CaseNodeKind.Condition: return "조건";
                case CaseNodeKind.All: return "모두 충족 (AND)";
                case CaseNodeKind.Any: return "하나 이상 충족 (OR)";
                case CaseNodeKind.Outcome: return "케이스 결과";
                case CaseNodeKind.Mail: return "메일 수신";
                case CaseNodeKind.Information: return "자료 획득";
                case CaseNodeKind.MailChoice: return "메일 선택지";
                case CaseNodeKind.Conversation: return "대화 시작";
                case CaseNodeKind.Dialogue: return "대사";
                default: return kind.ToString();
            }
        }

        private static Color Tint(CaseNodeKind kind)
        {
            switch (kind)
            {
                case CaseNodeKind.Command: return new Color(0.33f, 0.72f, 0.69f);
                case CaseNodeKind.Response: return new Color(0.49f, 0.64f, 0.92f);
                case CaseNodeKind.All:
                case CaseNodeKind.Any: return new Color(0.69f, 0.58f, 0.84f);
                case CaseNodeKind.Outcome: return new Color(0.82f, 0.66f, 0.38f);
                case CaseNodeKind.Mail: return new Color(0.84f, 0.68f, 0.42f);
                case CaseNodeKind.MailChoice: return new Color(0.91f, 0.55f, 0.31f);
                case CaseNodeKind.Conversation:
                case CaseNodeKind.Dialogue: return new Color(0.49f, 0.70f, 0.93f);
                case CaseNodeKind.Information: return new Color(0.56f, 0.74f, 0.47f);
                default: return new Color(0.56f, 0.66f, 0.71f);
            }
        }
    }
}
