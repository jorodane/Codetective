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
        private const string AllData = "전체";
        private const string SharedData = "공용 자료";
        [SerializeField] private string dataType = AllData;
        [SerializeField] private string search = "";

        private Vector2 typeScroll, dataScroll, browserDragStart;
        private string pingedObject, revealObject;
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
                if (query != search) { search = query; dataScroll = Vector2.zero; pingedObject = revealObject = null; }
                using (new EditorGUI.DisabledScope(IsStandaloneGraph))
                {
                    if (GUILayout.Button("현장 지도", EditorStyles.toolbarButton, GUILayout.Width(66)))
                    {
                        OpenMaterial(MaterialView.Map);
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("자료 추가", EditorStyles.toolbarButton, GUILayout.Width(70))) AddCaseObject();
                }
            }
            GUILayout.EndArea();
            if (area.height <= toolbarHeight || area.width < 112) return;

            CaseObject[] items = document.objects.Where(item => item != null).ToArray();
            var localIds = new HashSet<string>(items.Select(item => item.id), StringComparer.Ordinal);
            Datum[] local = items.Select(item =>
            {
                Datum value = BranchPlan.Object(item.id) ?? new Datum { id = item.id, schemaId = item.schema, label = item.label ?? item.id ?? "" };
                value.labelKey = item.labelKey;
                return value;
            }).ToArray();
            Datum[] shared = BranchPlan.Objects.Where(item => !localIds.Contains(item.id)).ToArray();
            string[] types = items.Select(item => item.schema).Where(schema => !string.IsNullOrEmpty(schema))
                .Distinct(StringComparer.Ordinal).OrderBy(BranchPlan.SchemaName, StringComparer.Ordinal).Prepend(AllData).ToArray();
            if (shared.Length > 0) types = types.Append(SharedData).ToArray();
            if (!types.Contains(dataType)) dataType = AllData;
            bool Matches(string value) => (value ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
            bool filtering = !string.IsNullOrWhiteSpace(search);
            var aliases = new HashSet<string>(StringComparer.Ordinal);
            if (filtering)
            {
                var keys = new HashSet<string>((document.translations ?? Array.Empty<TextTranslation>())
                    .Where(t => t != null && Matches(t.text)).Select(t => t.key), StringComparer.Ordinal);
                foreach (var item in items)
                    if (!string.IsNullOrEmpty(item.labelKey) && keys.Contains(item.labelKey) ||
                        item.names?.Any(n => n != null && Matches(n.name)) == true)
                        aliases.Add(item.id);
            }
            Datum[] visible = (dataType == SharedData ? shared : local.Where(item => dataType == AllData || item.schemaId == dataType))
                .Where(item => !filtering || Matches(item.label) || Matches(item.labelKey) || aliases.Contains(item.id))
                .OrderBy(item => item.label, StringComparer.Ordinal).ToArray();

            float typeWidth = Mathf.Min(area.width * 0.46f, Mathf.Clamp(area.width * 0.25f, 98, 154));
            Rect folders = new Rect(area.x, area.y + toolbarHeight, typeWidth, area.height - toolbarHeight);
            Rect grid = new Rect(folders.xMax + 1, folders.y, area.width - typeWidth - 1, folders.height);
            EditorGUI.DrawRect(folders, new Color(0.19f, 0.21f, 0.24f));
            EditorGUI.DrawRect(new Rect(folders.xMax, folders.y, 1, folders.height), new Color(0.29f, 0.32f, 0.35f));
            DrawTypeFolders(folders, types);
            DrawDataTiles(grid, visible, items.Length == 0 && dataType != SharedData);
        }

        private void DrawTypeFolders(Rect bounds, string[] types)
        {
            const float rowHeight = 25;
            folderIcon ??= EditorGUIUtility.IconContent("Folder Icon").image;
            float contentHeight = types.Length * rowHeight + 8;
            if (revealObject != null)
            {
                int index = Array.IndexOf(types, dataType);
                if (index >= 0) typeScroll.y = RevealScroll(typeScroll.y, bounds.height, 4 + index * rowHeight, rowHeight, contentHeight);
            }
            typeScroll = BeginBrowserScroll(bounds, typeScroll, contentHeight, out float width);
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
                pingedObject = revealObject = null;
            }
            GUI.EndScrollView();
        }

        private void DrawDataTiles(Rect bounds, Datum[] items, bool emptyCase)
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
            float contentHeight = rows * (tileHeight + gap) + gap;
            if (revealObject != null)
            {
                int index = Array.FindIndex(items, item => item.id == revealObject);
                if (index >= 0)
                    dataScroll.y = RevealScroll(dataScroll.y, bounds.height, gap + index / columns * (tileHeight + gap), tileHeight, contentHeight);
                if (Event.current.type == EventType.Repaint) revealObject = null;
            }
            bool pointerInBrowser = bounds.Contains(Event.current.mousePosition);
            dataScroll = BeginBrowserScroll(bounds, dataScroll, contentHeight, out _);
            dataIcon ??= EditorGUIUtility.IconContent("ScriptableObject Icon").image;
            tileName ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Clip };
            tileType ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
            for (int i = 0; i < items.Length; i++)
            {
                Rect tile = new Rect(gap + (i % columns) * (tileWidth + gap), gap + (i / columns) * (tileHeight + gap), tileWidth, tileHeight);
                Datum item = items[i];
                bool selected = selectedObject == item.id;
                bool pinged = pingedObject == item.id;
                string type = BranchPlan.SchemaName(item.schemaId) ?? "자료";
                string label = item.label;
                if (Event.current.type == EventType.Repaint)
                {
                    Color fill = selected ? new Color(0.23f, 0.36f, 0.44f) : pinged ? new Color(0.42f, 0.34f, 0.19f) :
                        pointerInBrowser && tile.Contains(Event.current.mousePosition) ?
                        new Color(0.24f, 0.28f, 0.31f) : new Color(0.19f, 0.22f, 0.25f);
                    EditorGUI.DrawRect(tile, fill);
                    DrawBorder(tile, pinged ? new Color(0.98f, 0.76f, 0.36f) :
                        selected ? new Color(0.43f, 0.74f, 0.83f) : new Color(0.29f, 0.32f, 0.35f));
                }
                GUI.Label(new Rect(tile.center.x - 11, tile.y + 5, 22, 22), new GUIContent(dataIcon));
                GUI.Label(new Rect(tile.x + 6, tile.y + 30, tile.width - 12, 30), new GUIContent(label, label), tileName);
                GUI.Label(new Rect(tile.x + 6, tile.yMax - 17, tile.width - 12, 15), type, tileType);
                HandleDataTile(tile, item, pointerInBrowser);
            }
            GUI.EndScrollView();
        }

        private void HandleDataTile(Rect tile, Datum item, bool pointerInBrowser)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive, tile);
            Event input = Event.current;
            bool hovered = pointerInBrowser && tile.Contains(input.mousePosition);
            switch (input.GetTypeForControl(control))
            {
                case EventType.MouseDown when hovered && input.button == 0:
                    if (input.clickCount == 2)
                    {
                        var target = document.objects.Find(o => o?.id == item.id);
                        var mode = ViewFor(target);
                        if (mode != MaterialView.Graph)
                        {
                            input.Use();
                            GUI.FocusControl(null);
                            OpenMaterial(mode, target);
                            break;
                        }
                    }
                    browserDragStart = input.mousePosition;
                    GUIUtility.hotControl = control;
                    input.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == control:
                    if ((input.mousePosition - browserDragStart).sqrMagnitude < 16 || BranchPlan.Object(item.id) == null) break;
                    GUIUtility.hotControl = 0;
                    GUIUtility.keyboardControl = 0;
                    EditorGUIUtility.editingTextField = false;
                    StartReferenceDrag(item);
                    input.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == control && input.button == 0:
                    GUIUtility.hotControl = 0;
                    input.Use();
                    if (!hovered) break;
                    GUI.FocusControl(null);
                    GUIUtility.keyboardControl = 0;
                    EditorGUIUtility.editingTextField = false;
                    CaseObject local = document.objects.Find(candidate => candidate?.id == item.id);
                    if (local != null) SelectObject(local);
                    else PingReference(item.id);
                    Repaint();
                    break;
            }
        }

        private void PingReference(string id)
        {
            if (BranchPlan.Object(id) == null) return;
            CaseObject local = document.objects.Find(item => item?.id == id);
            dataType = local?.schema ?? SharedData;
            search = "";
            pingedObject = revealObject = id;
            Repaint();
        }

        private static float RevealScroll(float scroll, float viewport, float top, float height, float contentHeight)
        {
            if (top < scroll) scroll = top;
            else if (top + height > scroll + viewport) scroll = top + height - viewport;
            return Mathf.Clamp(scroll, 0, Mathf.Max(0, contentHeight - viewport));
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
            pingedObject = revealObject = null;
            if (selectedObject == item.id) return;
            ClearSelection(keepMap: true);
            connecting = "";
            selectedObject = item.id;
            inspectorScroll = Vector2.zero;
            Repaint();
        }

        private void ResetBrowser()
        {
            dataType = AllData;
            search = "";
            pingedObject = revealObject = null;
            typeScroll = dataScroll = Vector2.zero;
        }
    }
}
