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
        private void DrawFieldMapSettings(CaseObject item, EntitySchema schema)
        {
            if (item.shared) return;
            var place = new Parameter("place", DataKind.Place);
            if (schema.Kind == DataKind.Place)
            {
                FieldLayout layout = item.map;
                bool enabled = layout?.enabled == true;
                if (EditorGUILayout.Toggle("현장 지도", enabled) != enabled)
                {
                    Change("Toggle field map", () =>
                    {
                        item.map ??= new FieldLayout();
                        item.map.enabled = !enabled;
                    });
                    return;
                }
                if (!enabled) return;
                EditorGUILayout.LabelField("지도 칸  /  왼쪽 위부터 1~9", EditorStyles.miniLabel);
                int cell = GUILayout.SelectionGrid(layout.row * 3 + layout.column,
                    new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9" }, 3);
                if (cell != layout.row * 3 + layout.column)
                    Change("Move room", () => { layout.column = cell % 3; layout.row = cell / 3; });
                int entry = Mathf.Max(0, EditorGUILayout.IntField("외부 진입 거리 (m)", layout.entryMeters));
                if (entry != layout.entryMeters) Change("Change deployment distance", () => layout.entryMeters = entry);
                EditorGUILayout.LabelField("0은 내부 구역입니다. 양방향 통로는 한쪽에서만 등록합니다.", EditorStyles.wordWrappedMiniLabel);
                var exits = layout.passages ?? Array.Empty<FieldPassage>();
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("통로", exits.Length.ToString());
                    if (GUILayout.Button("+", GUILayout.Width(28)))
                        Change("Add passage", () => layout.passages = exits.Append(new FieldPassage()).ToArray());
                }
                foreach (var exit in exits)
                {
                    DrawObjectPicker(exit.otherId, "통로 반대편", place,
                        next => Change("Set passage", () => exit.otherId = next?.id ?? ""), true, "연결 장소");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        int meters = Mathf.Max(1, EditorGUILayout.IntField("거리 (m)", exit.meters));
                        if (meters != exit.meters) Change("Set passage length", () => exit.meters = meters);
                        if (GUILayout.Button("-", GUILayout.Width(28)))
                            Change("Delete passage", () => layout.passages = exits.Where(e => e != exit).ToArray());
                    }
                }
                return;
            }
            if (schema.Kind != DataKind.Person && schema.Kind != DataKind.Item) return;
            var point = item.placement;
            DrawObjectPicker(point?.placeId ?? "", "배치 없음", place, next => Change("Place field object", () =>
            {
                item.placement ??= new FieldPlacement();
                item.placement.placeId = next?.id ?? "";
            }), true, "현장 위치");
            if (string.IsNullOrEmpty(point?.placeId)) return;
            EditorGUI.BeginChangeCheck();
            int x = EditorGUILayout.IntSlider("가로 (%)", point.x, 0, 100);
            int y = EditorGUILayout.IntSlider("세로 (%)", point.y, 0, 100);
            bool person = schema.Kind == DataKind.Person;
            int minutes = person ? Mathf.Max(0, EditorGUILayout.IntField("위치 교대 (분)", point.patrolMinutes)) : 0;
            int ax = point.alternateX, ay = point.alternateY;
            if (minutes > 0)
            {
                ax = EditorGUILayout.IntSlider("두 번째 가로 (%)", ax, 0, 100);
                ay = EditorGUILayout.IntSlider("두 번째 세로 (%)", ay, 0, 100);
            }
            bool stationary = !person && EditorGUILayout.Toggle("고정 설치물", point.fixedObject);
            bool issued = !person && !stationary && EditorGUILayout.Toggle("발견한 Thread가 소지", point.handToThread);
            string form = EditorGUILayout.TextField("상태", point.form ?? "");
            string changed = EditorGUILayout.TextField("변경 후 상태", point.changedForm ?? "");
            if (EditorGUI.EndChangeCheck())
                Change("Edit field marker", () =>
                {
                    point.x = x; point.y = y; point.patrolMinutes = minutes; point.alternateX = ax; point.alternateY = ay;
                    point.fixedObject = stationary; point.handToThread = issued; point.form = form; point.changedForm = changed;
                });
            FieldSignal("등장 시점", point.appearTrigger, value => point.appearTrigger = value);
            if (!string.IsNullOrEmpty(point.changedForm))
                FieldSignal("상태 변경 시점", point.changeTrigger, value => point.changeTrigger = value);
        }

        private void FieldSignal(string label, string current, Action<string> assign)
        {
            var responses = document.nodes.Where(n => n.kind == CaseNodeKind.Response).ToArray();
            string[] flags = responses.Select(n => CodeCaseCompiler.ReportFlag(document.id, n.id)).Prepend("").ToArray();
            int selected = Array.IndexOf(flags, current ?? "");
            string[] captions = responses.Select(n => n.phase + " · " + n.DisplayName).Prepend("조건 없음").ToArray();
            if (selected < 0) { selected = flags.Length; captions = captions.Append(current).ToArray(); }
            int next = EditorGUILayout.Popup(label, selected, captions);
            if (next != selected && next >= 0 && next < flags.Length) Change("Change field signal", () => assign(flags[next]));
        }
    }
}
