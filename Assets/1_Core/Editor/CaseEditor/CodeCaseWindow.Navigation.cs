using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        [Serializable]
        private sealed class GraphAncestor
        {
            public ScriptableObject asset;
            public string title, sourceId;
            public Vector2 pan;
            public float zoom;
        }

        // Conversation scopes share their current document. Linked consultation pools
        // are separate assets, so remember the document and its canvas view.
        [SerializeField] private List<GraphAncestor> graphAncestors = new List<GraphAncestor>();
        private List<GraphAncestor> GraphAncestors => graphAncestors ??= new List<GraphAncestor>();
        private bool HasGraphParent => InsideConversation || GraphAncestors.Count > 0;

        private void ClearGraphParents() => GraphAncestors.Clear();

        private void EnterLinkedGraph(ScriptableObject asset, string sourceId)
        {
            if (asset == consultationAsset || !CanSwitchDocument()) return;
            var parent = new GraphAncestor
            {
                asset = consultationAsset, title = document.title, sourceId = sourceId,
                pan = InsideConversation ? outerGraphPan : pan,
                zoom = InsideConversation ? outerGraphZoom : zoom
            };
            Guard(() =>
            {
                LoadConsultationAsset(asset, keepParents: true);
                GraphAncestors.Add(parent);
            });
        }

        private void ReturnToLinkedParent(int index)
        {
            if (index < 0 || index >= GraphAncestors.Count || !CanSwitchDocument()) return;
            GraphAncestor parent = GraphAncestors[index];
            Guard(() =>
            {
                LoadConsultationAsset(parent.asset, keepParents: true);
                GraphAncestors.RemoveRange(index, GraphAncestors.Count - index);
                pan = parent.pan;
                zoom = parent.zoom > 0 ? parent.zoom : 1;
                frameGraph = focusEntry = false;
                if (Node(parent.sourceId) is CaseNode root) FocusNode(root);
                Repaint();
            });
        }

        private void NavigateGraphParent()
        {
            if (InsideConversation) LeaveConversation();
            else if (GraphAncestors.Count > 0) ReturnToLinkedParent(GraphAncestors.Count - 1);
        }

        private void DrawGraphBreadcrumbs(Rect area)
        {
            EditorGUI.DrawRect(area, new Color(0.16f, 0.19f, 0.21f));
            if (!IsStandaloneGraph && !InsideConversation)
            {
                float width = Mathf.Min(260, area.width * 0.4f);
                var button = new Rect(area.xMax - width - 6, area.y + 2, width, area.height - 4);
                area.width -= width + 10;
                string currentPhase = Node(selectedNode)?.phase;
                string caption = string.IsNullOrEmpty(currentPhase) ? "국면으로 이동" : currentPhase;
                if (GUI.Button(button, new GUIContent(caption, "해당 국면의 노드만 화면에 맞춥니다. 연결과 실행 순서는 그대로 유지됩니다."), EditorStyles.toolbarDropDown))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent("전체 그래프"), false, () => { ClearSelection(); frameGraph = true; Repaint(); });
                    foreach (var group in GraphNodes().GroupBy(n => n.phase ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
                    {
                        CaseNode[] members = group.ToArray();
                        string label = (group.Key.Length == 0 ? "미지정" : MenuText(group.Key)) + "  (" + members.Length + ")";
                        menu.AddItem(new GUIContent(label), currentPhase == group.Key, () =>
                        {
                            ClearSelection();
                            FocusNode(members.OrderBy(n => n.x).ThenBy(n => n.y).First());
                            focusEntry = frameGraph = false;
                            FitNodes(members);
                            Repaint();
                        });
                    }
                    menu.DropDown(button);
                }
            }
            var buttonStyle = new GUIStyle(EditorStyles.toolbarButton) { clipping = TextClipping.Clip };
            var currentStyle = new GUIStyle(EditorStyles.miniBoldLabel) { clipping = TextClipping.Clip,
                alignment = TextAnchor.MiddleLeft };
            Rect up = new Rect(area.x + 6, area.y + 3, 27, area.height - 6);
            using (new EditorGUI.DisabledScope(!HasGraphParent))
                if (GUI.Button(up, new GUIContent("↑", "상위 그래프 · 빈 공간을 더블클릭해도 이동합니다."), buttonStyle))
                {
                    NavigateGraphParent();
                    return;
                }

            int documentIndex = GraphAncestors.Count;
            var titles = GraphAncestors.Select(parent => parent.title).ToList();
            titles.Add(document.title);
            if (InsideConversation) titles.Add(Node(openConversationId).DisplayName);
            int current = titles.Count - 1;
            if (hasUnsavedChanges) titles[current] += " *";

            const float separatorWidth = 16;
            var contents = titles.Select(title => new GUIContent(string.IsNullOrEmpty(title) ? "그래프" : title, title)).ToArray();
            float[] widths = contents.Select((content, index) => Mathf.Max(42, (index == current ? currentStyle : buttonStyle)
                .CalcSize(content).x + 12)).ToArray();
            float x = up.xMax + 6;
            float available = Mathf.Max(0, area.xMax - x - 6 - separatorWidth * current);
            float scale = Mathf.Min(1, available / widths.Sum());
            for (int i = 0; i < titles.Count; i++)
            {
                Rect crumb = new Rect(x, up.y, widths[i] * scale, up.height);
                if (i == current) GUI.Label(crumb, contents[i], currentStyle);
                else if (GUI.Button(crumb, contents[i], buttonStyle))
                {
                    if (i == documentIndex) LeaveConversation();
                    else ReturnToLinkedParent(i);
                    return;
                }
                x = crumb.xMax;
                if (i < current)
                {
                    GUI.Label(new Rect(x + 4, up.y, separatorWidth - 4, up.height), "›", EditorStyles.miniLabel);
                    x += separatorWidth;
                }
            }
        }
    }
}
