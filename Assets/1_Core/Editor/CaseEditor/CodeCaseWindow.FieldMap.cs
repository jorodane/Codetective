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
                    if (enabled) Change("Disable field map", () => layout.enabled = false);
                    else
                    {
                        int preferred = layout == null ? 4 : layout.row * 3 + layout.column;
                        int free = Enumerable.Range(0, 9).Prepend(preferred).Where(i => BranchPlan.CanPlace(item, i)).DefaultIfEmpty(-1).First();
                        if (free < 0) SetStatus("지도에 빈 칸이 없습니다.", MessageType.Warning);
                        else Change("Enable field map", () => BranchPlan.PlaceOnMap(item, free));
                    }
                    return;
                }
                if (!enabled) return;
                EditorGUILayout.LabelField("지도 칸  /  왼쪽 위부터 1~9", EditorStyles.miniLabel);
                int cell = GUILayout.SelectionGrid(layout.row * 3 + layout.column,
                    new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9" }, 3);
                if (cell != layout.row * 3 + layout.column)
                    Guard(() => Change("Move room", () => BranchPlan.PlaceOnMap(item, cell)));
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
                DrawFieldSounds(item);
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

        private void DrawFieldSounds(CaseObject item)
        {
            var layout = item.map;
            var cues = layout.sounds ?? Array.Empty<FieldSoundCue>();
            if (editedRecording != item) { editedRecording = item; SelectSegment(0); }
            segmentIndex = Mathf.Clamp(segmentIndex, 0, Math.Max(0, cues.Length - 1));
            EditorGUILayout.Space(5);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("현장음", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label((cues.Length == 0 ? 0 : segmentIndex + 1) + " / " + cues.Length);
                if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(26)))
                {
                    int at = Math.Min(segmentIndex + 1, cues.Length);
                    Change("Add field sound", () =>
                    {
                        var list = cues.ToList();
                        list.Insert(at, new FieldSoundCue());
                        layout.sounds = list.ToArray();
                    });
                    SelectSegment(at);
                    return;
                }
                if (cues.Length == 0) return;
                if (GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(26)))
                {
                    Change("Remove field sound", () => layout.sounds = cues.Where((_, i) => i != segmentIndex).ToArray());
                    SelectSegment(Math.Max(0, segmentIndex - 1));
                    return;
                }
            }
            bool once = EditorGUILayout.Toggle("하루 한 번만 재생", layout.playOnce);
            if (once != layout.playOnce) Change("Change field sound cycle", () => layout.playOnce = once);
            EditorGUILayout.LabelField("09시부터 순서대로 진행합니다. 조건을 충족하지 않는 구간은 무음입니다.", EditorStyles.wordWrappedMiniLabel);
            if (cues.Any(c => c?.segment == null || !(c.segment.seconds >= 1 && c.segment.seconds <= 86400)))
            {
                if (GUILayout.Button("잘못된 구간을 30초로 복구"))
                    Change("Repair field sounds", () =>
                    {
                        for (int i = 0; i < cues.Length; i++)
                        {
                            cues[i] ??= new FieldSoundCue();
                            cues[i].segment ??= new RecordingSegment();
                            if (!(cues[i].segment.seconds >= 1 && cues[i].segment.seconds <= 86400)) cues[i].segment.seconds = 30;
                        }
                    });
                return;
            }
            double end = 0;
            var ends = cues.Select(c => end += c.segment.seconds).ToArray();
            RecordingPreview.Draw(ends, cues.Select(c => c.segment.Envelope()).ToArray(), segmentIndex, 0,
                (index, _) => { SelectSegment(index); Repaint(); },
                !IsStandaloneGraph && UsesActionFlow ? index =>
                { SelectSegment(index); ShowSoundMenu(item, cues[index]); Repaint(); } : (Action<int>)null);
            var cue = cues[segmentIndex];
            double start = segmentIndex == 0 ? 0 : ends[segmentIndex - 1];
            EditorGUILayout.LabelField(RecordingPlayback.Clock(start) + " – " + RecordingPlayback.Clock(ends[segmentIndex]),
                EditorStyles.miniLabel);
            DrawSegmentFields(cue.segment, true);
            if (cue.segment.kind == RecordingPart.Silence) return;
            DrawObjectPicker(cue.sourceId, "고정 위치", new Parameter("source", DataKind.Any, "Physical"),
                value => Change("Assign sound origin", () => cue.sourceId = value?.id ?? ""), true, "소리 발생 대상");
            if (string.IsNullOrEmpty(cue.sourceId))
            {
                int x = EditorGUILayout.IntSlider("가로 (%)", cue.x, 0, 100);
                int y = EditorGUILayout.IntSlider("세로 (%)", cue.y, 0, 100);
                if (x != cue.x || y != cue.y) Change("Move sound origin", () => { cue.x = x; cue.y = y; });
            }
            else if (!document.objects.Any(o => o.id == cue.sourceId && !string.IsNullOrEmpty(o.placement?.placeId)))
                EditorGUILayout.HelpBox("지도에 배치한 인물 또는 물건을 선택하세요.", MessageType.Warning);
            else EditorGUILayout.LabelField("이 방에서 관측된 대상의 수신 당시 위치를 기록합니다.", EditorStyles.wordWrappedMiniLabel);
            FieldSignal("수신 시작 조건", cue.startTrigger, flag => cue.startTrigger = flag);
            FieldSignal("수신 종료 조건", cue.stopTrigger, flag => cue.stopTrigger = flag);
            string pin = EditorGUILayout.DelayedTextField("채록 시 조건 ID", cue.pinTrigger ?? "").Trim();
            if (pin != (cue.pinTrigger ?? "")) Change("Set sound marker", () => cue.pinTrigger = pin);
            if (UsesActionFlow && !IsStandaloneGraph && GUILayout.Button(SoundActionLabel(cue), WrappedButton))
            {
                Guard(() => OpenSoundCondition(item, cue));
                GUIUtility.ExitGUI();
            }
            if (pin.Length > 0)
                EditorGUILayout.LabelField("구간 전체를 수신한 뒤 파형을 클릭하면 이 조건이 켜집니다.", EditorStyles.wordWrappedMiniLabel);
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
