using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private bool connectOnMap, alternatePoint;
        private int passageMeters = 60;
        private string mapSource = "", mapDrag = "";
        private Vector2 mapPress;
        private GUIStyle mapName, mapCaption;
        private static readonly Color MapDim = new Color(0.26f, 0.49f, 0.36f);
        private static readonly Color MapWarning = new Color(1, 0.56f, 0.38f);

        private void DrawMapCanvas(Rect area)
        {
            GUI.BeginGroup(area);
            try
            {
                var e = Event.current;
                var local = new Rect(Vector2.zero, area.size);
                var plan = BranchPlan;
                var rooms = plan.MapRooms.ToArray();
                var reachable = plan.AccessibleRooms();
                var board = new Rect(6, 30, area.width - 12, area.height - 36);
                var cells = Enumerable.Range(0, 9).Select(i => new Rect(
                    board.x + i % 3 * board.width / 3 + 6, board.y + i / 3 * board.height / 3 + 6,
                    board.width / 3 - 12, board.height / 3 - 12)).ToArray();
                int hover = Array.FindIndex(cells, r => r.Contains(e.mousePosition));
                CaseObject owner = hover < 0 ? null : plan.RoomAt(hover);
                int control = GUIUtility.GetControlID(FocusType.Passive, board);
                if (!string.IsNullOrEmpty(mapSource) && !rooms.Any(o => o.id == mapSource)) mapSource = "";
                bool draggingMarker = GUIUtility.hotControl == control && (mapPress - e.mousePosition).sqrMagnitude > 16;
                bool external = e.type == EventType.DragUpdated || e.type == EventType.DragPerform;
                string draggedId = external || DragAndDrop.activeControlID == control ? DraggedReference()?.id : draggingMarker ? mapDrag : null;
                var dragged = draggedId == null ? null : document.objects.Find(o => o?.id == draggedId);
                bool valid = dragged != null && plan.CanPlace(dragged, hover, draggingMarker && alternatePoint);
                mapName ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
                mapCaption ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };

                if (materialPreview)
                    GUI.Label(new Rect(8, 3, area.width - 16, 22), "전체 배치  /  " + rooms.Length + "개 구역", EditorStyles.boldLabel);
                else
                {
                    bool connect = GUI.Toolbar(new Rect(7, 4, 130, 20), connectOnMap ? 1 : 0, new[] { "배치", "통로" }, EditorStyles.miniButton) == 1;
                    if (connect != connectOnMap) { connectOnMap = connect; mapSource = ""; }
                    if (connectOnMap)
                    {
                        GUI.Label(new Rect(145, 4, 32, 20), "거리");
                        passageMeters = Mathf.Max(1, EditorGUI.IntField(new Rect(177, 4, 52, 19), passageMeters));
                        GUI.Label(new Rect(232, 4, 14, 20), "m");
                        GUI.Label(new Rect(251, 4, area.width - 252, 20), string.IsNullOrEmpty(mapSource) ?
                            "출발할 방 선택" : BranchPlan.Label(mapSource) + " → 도착할 방 선택", EditorStyles.miniLabel);
                    }
                    else
                    {
                        int isolated = rooms.Length - reachable.Count;
                        string hint = rooms.Length == 0 ? "장소를 빈 칸에 놓으세요." : isolated > 0 ?
                            "진입 경로 없음  " + isolated + "곳" : "외부 진입 가능  " + reachable.Count + " / " + rooms.Length;
                        GUI.Label(new Rect(148, 4, area.width - 151, 20), hint, EditorStyles.miniLabel);
                    }
                }

                for (int i = 0; i < cells.Length; i++)
                {
                    var room = plan.RoomAt(i);
                    var r = cells[i];
                    bool active = room != null && (room.id == selectedObject || room.id == mapSource);
                    Color ink = room == null ? MapDim : !materialPreview && !reachable.Contains(room.id) ? MapWarning : MonitorInk;
                    if (room != null)
                    {
                        EditorGUI.DrawRect(r, active ? new Color(0.13f, 0.23f, 0.16f) : new Color(0.06f, 0.13f, 0.09f));
                        string name = plan.Label(room.id);
                        mapName.normal.textColor = materialPreview ? MapDim : ink;
                        var textRect = materialPreview ? r : new Rect(r.x + 2, r.y + 1, r.width - 4, 18);
                        GUI.Label(textRect, new GUIContent(name, name), mapName);
                        if (!materialPreview && room.map.entryMeters > 0)
                        {
                            mapCaption.normal.textColor = MonitorInk;
                            GUI.Label(new Rect(r.x + 2, r.yMax - 16, r.width - 4, 15), "진입 " + room.map.entryMeters + "m", mapCaption);
                        }
                    }
                    else if (materialPreview) continue;
                    else
                    {
                        mapCaption.normal.textColor = MapDim;
                        GUI.Label(r, (i + 1).ToString(), mapCaption);
                    }
                    if (i == hover && dragged != null && !materialPreview) ink = valid ? SelectedInk : MapWarning;
                    else if (active || !materialPreview && room != null && i == hover) ink = SelectedInk;
                    DrawBorder(r, ink);
                }

                foreach (var (from, to, exit) in plan.MapPassages())
                {
                    Rect a = cells[Cell(from)], b = cells[Cell(to)];
                    Vector2 delta = b.center - a.center;
                    float span = Mathf.Max(Mathf.Abs(delta.x) / a.width, Mathf.Abs(delta.y) / a.height);
                    var inset = span > 0 ? delta * (0.5f / span) : Vector2.zero;
                    MapLine(a.center + inset, b.center - inset, MonitorInk);
                    var tag = new Rect(0, 0, 44, 16) { center = (a.center + b.center) * 0.5f };
                    EditorGUI.DrawRect(tag, MonitorBackground);
                    mapCaption.normal.textColor = !materialPreview && tag.Contains(e.mousePosition) ? SelectedInk : MonitorInk;
                    GUI.Label(tag, new GUIContent(exit.meters + "m", plan.Label(from.id) + " ↔ " + plan.Label(to.id)), mapCaption);
                    if (materialPreview || !tag.Contains(e.mousePosition) || e.type != EventType.MouseDown || e.button != 0) continue;
                    if (e.alt) Change("Remove passage", () => from.map.passages = from.map.passages.Where(p => p != exit).ToArray());
                    else SelectObject(from);
                    e.Use();
                }

                CaseObject marker = null;
                bool alternate = false;
                foreach (var item in document.objects.Where(o => o != null && !o.shared && !string.IsNullOrEmpty(o.placement?.placeId))
                    .OrderBy(o => o.id == selectedObject))
                {
                    var point = item.placement;
                    var room = rooms.FirstOrDefault(o => o.id == point.placeId);
                    if (room == null) continue;
                    var field = MapInterior(cells[Cell(room)]);
                    bool person = plan.Schema(item.id)?.Kind == DataKind.Person;
                    var pos = Rect.NormalizedToPoint(field, new Vector2(point.x, point.y) / 100);
                    if (!materialPreview && point.patrolMinutes > 0)
                    {
                        var second = Rect.NormalizedToPoint(field, new Vector2(point.alternateX, point.alternateY) / 100);
                        MapLine(pos, second, MapDim);
                        var handle = new Rect(second.x - 5, second.y - 5, 10, 10);
                        DrawBorder(handle, MapDim);
                        if (handle.Contains(e.mousePosition)) { marker = item; alternate = true; }
                    }
                    var hit = new Rect(pos.x - 7, pos.y - 7, 14, 14);
                    if (hit.Contains(e.mousePosition)) { marker = item; alternate = false; }
                    bool selected = !materialPreview && (item.id == selectedObject || marker == item);
                    var ink = selected ? SelectedInk : MonitorInk;
                    var dot = new Rect(pos.x - 3, pos.y - 3, 7, 7);
                    if (person)
                    {
                        var saved = Handles.color;
                        Handles.color = ink;
                        if (e.type == EventType.Repaint) Handles.DrawSolidDisc(pos, Vector3.forward, 4);
                        Handles.color = saved;
                    }
                    else DrawBorder(dot, ink);
                    if (selected) DrawBorder(hit, ink);
                    if (field.height < 18 && !selected && !materialPreview) continue;
                    mapCaption.normal.textColor = ink;
                    string name = plan.Label(item.id);
                    float width = Mathf.Min(104, field.width);
                    var label = new Rect(Mathf.Clamp(pos.x - width / 2, field.x, field.xMax - width), pos.y + 4, width, 15);
                    GUI.Label(label, new GUIContent(name, name), mapCaption);
                }
                if (materialPreview) return;
                if (draggingMarker && dragged != null)
                {
                    mapCaption.normal.textColor = valid ? SelectedInk : MapWarning;
                    GUI.Label(new Rect(e.mousePosition + new Vector2(-65, -24), new Vector2(130, 20)), plan.Label(draggedId), mapCaption);
                }
                void Place()
                {
                    Vector2 xy = Rect.PointToNormalized(MapInterior(cells[hover]), e.mousePosition);
                    Change("Place on field map", () => plan.PlaceOnMap(dragged, hover, Mathf.RoundToInt(100 * xy.x),
                        Mathf.RoundToInt(100 * xy.y), !external && alternatePoint));
                    SelectObject(dragged);
                }
                if (external && board.Contains(e.mousePosition) && dragged != null)
                {
                    DragAndDrop.activeControlID = e.type == EventType.DragUpdated ? control : 0;
                    DragAndDrop.visualMode = valid ? DragAndDropVisualMode.Move : DragAndDropVisualMode.Rejected;
                    if (valid && e.type == EventType.DragPerform) { DragAndDrop.AcceptDrag(); Place(); }
                    e.Use();
                    Repaint();
                }
                else if (e.type == EventType.MouseDown && e.button == 0 && owner != null && local.Contains(e.mousePosition))
                {
                    GUI.FocusControl(null);
                    if (connectOnMap)
                    {
                        var start = rooms.FirstOrDefault(o => o.id == mapSource);
                        mapSource = start == null ? owner.id : "";
                        if (start != null && start != owner)
                        {
                            Guard(() => Change("Connect rooms", () => plan.ConnectRooms(start, owner, passageMeters)));
                            SelectObject(start);
                        }
                    }
                    else
                    {
                        var target = marker ?? owner;
                        SelectObject(target);
                        mapDrag = target.id;
                        mapPress = e.mousePosition;
                        alternatePoint = alternate;
                        GUIUtility.hotControl = control;
                    }
                    e.Use();
                    Repaint();
                }
                else if (GUIUtility.hotControl == control)
                {
                    if (e.type == EventType.MouseDrag) { e.Use(); Repaint(); }
                    if (e.type == EventType.MouseUp || e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                    {
                        GUIUtility.hotControl = 0;
                        if (valid && e.type == EventType.MouseUp) Place();
                        mapDrag = "";
                        e.Use();
                        Repaint();
                    }
                }
            }
            finally { GUI.EndGroup(); }
        }

        private static int Cell(CaseObject room) => Mathf.Clamp(room.map.row * 3 + room.map.column, 0, 8);
        private static Rect MapInterior(Rect cell)
        {
            float padding = Mathf.Min(20, (cell.height - 6) / 2);
            return new Rect(cell.x + 8, cell.y + padding, cell.width - 16, cell.height - 2 * padding);
        }

        private static void MapLine(Vector2 a, Vector2 b, Color ink)
        {
            if (Event.current.type != EventType.Repaint) return;
            var saved = Handles.color;
            Handles.color = ink;
            Handles.DrawLine(a, b);
            Handles.color = saved;
        }
    }
}
