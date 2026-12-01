using System;
using System.Linq;
using Codetective.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private const string AllData = "전체";
        [SerializeField] private string dataType = AllData;
        [SerializeField] private string search = "";

        private Vector2 typeScroll, dataScroll;
        private GUIStyle tileName, tileType;
        private Texture folderIcon, dataIcon;

        private void DrawBrowser(Rect area)
        {
            const float toolbarHeight = 23;
            EditorGUI.DrawRect(area, new Color(0.16f, 0.18f, 0.20f));
            GUILayout.BeginArea(new Rect(area.x, area.y, area.width, toolbarHeight));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("자료", EditorStyles.miniBoldLabel, GUILayout.Width(40));
                GUILayout.Label("검색", EditorStyles.miniLabel, GUILayout.Width(29));
                string query = EditorGUILayout.TextField(search);
                if (query != search) { search = query; dataScroll = Vector2.zero; }
                if (GUILayout.Button("자료 추가", EditorStyles.toolbarButton, GUILayout.Width(76))) AddCaseObject();
            }
            GUILayout.EndArea();
            if (area.height <= toolbarHeight || area.width < 112) return;

            CaseObject[] items = document.objects.Where(item => item != null).ToArray();
            string[] types = items.Select(item => item.schema).Where(schema => !string.IsNullOrEmpty(schema))
                .Distinct(StringComparer.Ordinal).OrderBy(BranchPlan.SchemaName, StringComparer.Ordinal).Prepend(AllData).ToArray();
            if (!types.Contains(dataType)) dataType = AllData;
            CaseObject[] visible = items.Where(item => (dataType == AllData || item.schema == dataType) &&
                (string.IsNullOrWhiteSpace(search) || BranchPlan.Label(item.id).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (item.labelKey ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(item => BranchPlan.Label(item.id), StringComparer.Ordinal).ToArray();

            float typeWidth = Mathf.Min(area.width * 0.46f, Mathf.Clamp(area.width * 0.25f, 98, 154));
            Rect folders = new Rect(area.x, area.y + toolbarHeight, typeWidth, area.height - toolbarHeight);
            Rect grid = new Rect(folders.xMax + 1, folders.y, area.width - typeWidth - 1, folders.height);
            EditorGUI.DrawRect(folders, new Color(0.19f, 0.21f, 0.24f));
            EditorGUI.DrawRect(new Rect(folders.xMax, folders.y, 1, folders.height), new Color(0.29f, 0.32f, 0.35f));
            DrawTypeFolders(folders, types);
            DrawDataTiles(grid, visible, items.Length == 0);
        }

        private void DrawTypeFolders(Rect bounds, string[] types)
        {
            const float rowHeight = 25;
            folderIcon ??= EditorGUIUtility.IconContent("Folder Icon").image;
            typeScroll = BeginBrowserScroll(bounds, typeScroll, types.Length * rowHeight + 8, out float width);
            for (int i = 0; i < types.Length; i++)
            {
                string type = types[i];
                string label = BranchPlan.SchemaName(type);
                Rect row = new Rect(3, i * rowHeight + 4, width - 6, rowHeight - 1);
                if (dataType == type) EditorGUI.DrawRect(row, new Color(0.24f, 0.37f, 0.45f));
                GUI.Label(new Rect(row.x + 4, row.y + 2, 19, 20), new GUIContent(folderIcon));
                GUI.Label(new Rect(row.x + 25, row.y + 3, Mathf.Max(0, row.width - 28), 19), new GUIContent(label, label), EditorStyles.miniLabel);
                if (!GUI.Button(row, GUIContent.none, GUIStyle.none) || type == dataType) continue;
                dataType = type;
                dataScroll = Vector2.zero;
            }
            GUI.EndScrollView();
        }

        private void DrawDataTiles(Rect bounds, CaseObject[] items, bool emptyCase)
        {
            if (items.Length == 0)
            {
                GUI.Label(new Rect(bounds.x + 12, bounds.y + 11, bounds.width - 24, 45),
                    emptyCase ? "이 케이스에 자료를 추가하세요." : "검색과 자료형에 맞는 자료가 없습니다.", EditorStyles.wordWrappedLabel);
                return;
            }

            const float gap = 7, tileHeight = 78, targetWidth = 122;
            float available = BrowserContentWidth(bounds) - gap;
            int columns = Mathf.Max(1, Mathf.FloorToInt(available / targetWidth));
            float tileWidth = available / columns - gap;
            int rows = (items.Length + columns - 1) / columns;
            dataScroll = BeginBrowserScroll(bounds, dataScroll, rows * (tileHeight + gap) + gap, out _);
            dataIcon ??= EditorGUIUtility.IconContent("ScriptableObject Icon").image;
            tileName ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Clip };
            tileType ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
            for (int i = 0; i < items.Length; i++)
            {
                Rect tile = new Rect(gap + (i % columns) * (tileWidth + gap), gap + (i / columns) * (tileHeight + gap), tileWidth, tileHeight);
                CaseObject item = items[i];
                bool selected = selectedObject == item.id;
                string type = BranchPlan.SchemaName(item.schema) ?? "자료";
                string label = BranchPlan.Label(item.id);
                if (Event.current.type == EventType.Repaint)
                {
                    Color fill = selected ? new Color(0.23f, 0.36f, 0.44f) : tile.Contains(Event.current.mousePosition) ?
                        new Color(0.24f, 0.28f, 0.31f) : new Color(0.19f, 0.22f, 0.25f);
                    EditorGUI.DrawRect(tile, fill);
                    DrawBorder(tile, selected ? new Color(0.43f, 0.74f, 0.83f) : new Color(0.29f, 0.32f, 0.35f));
                }
                GUI.Label(new Rect(tile.center.x - 11, tile.y + 5, 22, 22), new GUIContent(dataIcon));
                GUI.Label(new Rect(tile.x + 6, tile.y + 30, tile.width - 12, 30), new GUIContent(label, label), tileName);
                GUI.Label(new Rect(tile.x + 6, tile.yMax - 17, tile.width - 12, 15), type, tileType);
                if (GUI.Button(tile, GUIContent.none, GUIStyle.none))
                {
                    GUI.FocusControl(null);
                    GUIUtility.keyboardControl = 0;
                    SelectObject(item);
                }
            }
            GUI.EndScrollView();
        }

        private static float BrowserContentWidth(Rect bounds) =>
            bounds.width - GUI.skin.verticalScrollbar.fixedWidth - GUI.skin.verticalScrollbar.margin.left;

        private static Vector2 BeginBrowserScroll(Rect bounds, Vector2 scroll, float height, out float width)
        {
            width = BrowserContentWidth(bounds);
            scroll.x = 0;
            return GUI.BeginScrollView(bounds, scroll, new Rect(0, 0, width, height), false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
        }

        private void SelectObject(CaseObject item)
        {
            if (selectedObject == item.id) return;
            ClearSelection();
            connecting = "";
            selectedObject = item.id;
            inspectorScroll = Vector2.zero;
            Repaint();
        }

        private void ResetBrowser()
        {
            dataType = AllData;
            search = "";
            typeScroll = dataScroll = Vector2.zero;
        }
    }
}
