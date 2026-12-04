using System;
using System.Linq;
using Codetective.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private CaseParentExit[] parentExits = Array.Empty<CaseParentExit>();

        private CaseParentExit[] ExitsInScope(string scope) =>
            string.IsNullOrEmpty(scope) ? Array.Empty<CaseParentExit>() :
                CodeCaseConversationGraph.ParentExits(document, scope, GraphOwners);

        private CaseParentExit ExitFor(CaseNode target) => InsideConversation && target != null ?
            parentExits.FirstOrDefault(exit => exit.Target.id == target.id) : null;

        private Rect WireNodeRect(CaseNode node) => NodeRect(ExitFor(node)?.Layout ?? node);

        private void DrawParentExits(Rect bounds)
        {
            foreach (CaseParentExit exit in parentExits)
            {
                Rect rect = NodeRect(exit.Layout);
                if (!bounds.Overlaps(rect)) continue;
                Color accent = new Color(0.43f, 0.78f, 0.73f);
                EditorGUI.DrawRect(rect, new Color(0.15f, 0.28f, 0.29f));
                DrawBorder(rect, accent);
                EditorGUI.DrawRect(Input(rect), accent);
                GUI.Label(new Rect(rect.x + 12 * zoom, rect.y + 6 * zoom, rect.width - 24 * zoom, 22 * zoom),
                    "↗ 상위로 이동", nodeHeading);
                GUI.Label(new Rect(rect.x + 12 * zoom, rect.y + 33 * zoom, rect.width - 24 * zoom, 27 * zoom),
                    new GUIContent(NodeCaption(exit.Target), "상위 그래프의 실제 노드로 이동"), nodeSubtitle);
                EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            }
        }

        private bool HandleParentExitInput(Event input, Rect bounds)
        {
            if (input.type != EventType.MouseDown || input.button != 0 || input.alt || input.shift ||
                !bounds.Contains(input.mousePosition)) return false;
            CaseParentExit exit = parentExits.LastOrDefault(item => NodeRect(item.Layout).Contains(input.mousePosition));
            if (exit == null) return false;
            connecting = dragging = "";
            SelectNode(exit.Target);
            SetStatus("상위 그래프의 연결된 노드로 이동했습니다.");
            input.Use();
            return true;
        }
    }
}
