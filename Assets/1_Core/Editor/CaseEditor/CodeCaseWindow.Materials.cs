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
        private enum MaterialView { Graph, Map, Photo, Recording, Drawing }
        private static readonly string[] MaterialTitles = { "그래프", "현장 지도", "사진 판독", "녹취", "조사 도면" };
        private MaterialView materialView;
        private bool materialPreview;
        private string materialFeedback;
        private static readonly Color MonitorBackground = new Color(0.034f, 0.068f, 0.047f);
        private static readonly Color MonitorInk = new Color(0.61f, 0.89f, 0.67f);
        private static readonly Color SelectedInk = new Color(1f, 0.8f, 0.32f);

        private MaterialView ViewFor(CaseObject item)
        {
            if (IsStandaloneGraph || item == null || item.shared) return MaterialView.Graph;
            var schema = BranchPlan.Schema(item.id);
            if (schema?.Kind == DataKind.Place) return MaterialView.Map;
            if (schema?.Kind == DataKind.Photo) return MaterialView.Photo;
            if (schema?.IsA(BranchPlan.Schemas.Require("Recording")) == true) return MaterialView.Recording;
            return EvidenceLayout.Supports(schema) ? MaterialView.Drawing : MaterialView.Graph;
        }

        private void OpenMaterial(MaterialView mode, CaseObject item = null)
        {
            if (item != null) SelectObject(item);
            else if (mode == MaterialView.Map && (selectedNodes.Count > 0 || editingReport)) ClearSelection();
            EndInlineEdit();
            connecting = dragging = "";
            graphClipboardFocus = false;
            if (statusType == MessageType.Info) status = "";
            materialView = mode;
            materialPreview = false;
            ResetMaterialTools();
            inspectorScroll = Vector2.zero;
            Repaint();
        }

        private void ResetMaterialTools(bool keepSelection = false)
        {
            materialFeedback = "";
            soundPreview = null;
            photoView = null;
            photoHits = Array.Empty<CaseNode>();
            if (!keepSelection)
            {
                photoResponseId = null;
                photoOrigin = 0;
                newOrientation = PhotoOrientation.Either;
            }
            transcriptScroll = Vector2.zero;
            mapSource = mapDrag = "";
            connectOnMap = false;
        }

        private void CloseMaterial()
        {
            if (materialView == MaterialView.Graph) return;
            materialView = MaterialView.Graph;
            materialPreview = false;
            ResetMaterialTools();
            Repaint();
        }

        private void DrawMaterialHeader(Rect area)
        {
            EditorGUI.DrawRect(area, new Color(0.16f, 0.19f, 0.21f));
            var e = Event.current;
            if (GUI.Button(new Rect(6, area.y + 2, 108, 20), "‹  그래프로 복귀", EditorStyles.toolbarButton) ||
                e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && !EditorGUIUtility.editingTextField && GUIUtility.hotControl == 0)
            {
                CloseMaterial();
                GUIUtility.ExitGUI();
            }
            string title = MaterialTitles[(int)materialView];
            if (materialView != MaterialView.Map) title += "  /  " + BranchPlan.Label(selectedObject);
            GUI.Label(new Rect(124, area.y + 2, area.width - 306, 20), title + (hasUnsavedChanges ? " *" : ""), EditorStyles.boldLabel);
            int mode = GUI.Toolbar(new Rect(area.xMax - 170, area.y + 2, 164, 20), materialPreview ? 1 : 0,
                new[] { "편집", "미리보기" }, EditorStyles.miniButton);
            if (mode == (materialPreview ? 1 : 0)) return;
            materialPreview = mode == 1;
            inspectorScroll = Vector2.zero;
            ResetMaterialTools(keepSelection: true);
            GUI.FocusControl(null);
            Repaint();
            GUIUtility.ExitGUI();
        }

        private void DrawMaterial(Rect area)
        {
            canvasSize = area.size;
            EditorGUI.DrawRect(area, MonitorBackground);
            if (materialView == MaterialView.Map)
            {
                DrawMapCanvas(area);
                return;
            }
            var item = document.objects.Find(o => o?.id == selectedObject);
            inspectorPointerVisible = area.Contains(Event.current.mousePosition);
            GUILayout.BeginArea(new Rect(area.x + 7, area.y + 5, area.width - 14, area.height - 10));
            try
            {
                switch (materialView)
                {
                    case MaterialView.Photo: DrawPhotoWorkspace(item, area); break;
                    case MaterialView.Recording: DrawRecordingWorkspace(item, area); break;
                    case MaterialView.Drawing:
                        DrawInspection(item, BranchPlan.Schema(item.id).Kind == DataKind.Document, area);
                        break;
                }
            }
            finally { GUILayout.EndArea(); }
        }

        private void DrawMaterialSummary()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField(MaterialTitles[(int)materialView], EditorStyles.boldLabel);
            EditorGUILayout.LabelField(WorkspaceHint(), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(6);
            switch (materialView)
            {
                case MaterialView.Photo:
                    foreach (var hit in photoHits)
                    {
                        using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                        EditorGUILayout.LabelField(hit.DisplayName, EditorStyles.boldLabel);
                        var result = hit.response.result;
                        if (result != null)
                        {
                            string text = result.kind == DataKind.Text ? BranchPlan.Text(result.textKey,
                                string.IsNullOrEmpty(result.text) ? result.label : result.text) :
                                result.CanReferenceEntity ? BranchPlan.Label(result.id) : result.ToString();
                            EditorGUILayout.LabelField(text, EditorStyles.wordWrappedLabel);
                        }
                        if (GUILayout.Button("응답으로 이동", EditorStyles.miniButton))
                        {
                            JumpToNode(hit);
                            GUIUtility.ExitGUI();
                        }
                    }
                    break;
                case MaterialView.Drawing:
                    EditorGUILayout.LabelField(InspectionPreview.Names[(int)diagramSide], EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(materialFeedback, EditorStyles.wordWrappedLabel);
                    break;
                case MaterialView.Map:
                    var accessible = BranchPlan.AccessibleRooms();
                    foreach (var room in BranchPlan.MapRooms.OrderBy(Cell))
                    {
                        string state = !accessible.Contains(room.id) ? "진입 경로 없음" :
                            room.map.entryMeters > 0 ? "외부 진입 " + room.map.entryMeters + "m" : "내부";
                        string label = (Cell(room) + 1) + "   " + BranchPlan.Label(room.id) + "  ·  " + state;
                        if (!GUILayout.Button(label, WrappedButton, GUILayout.MinWidth(0))) continue;
                        OpenMaterial(MaterialView.Map, room);
                        GUIUtility.ExitGUI();
                    }
                    break;
                case MaterialView.Recording:
                    if (soundPreview == null) break;
                    for (int i = 0; i < soundPreview.Lines.Count; i++)
                    {
                        var line = soundPreview.Lines[i];
                        if (GUILayout.Toggle(i == soundPreview.Index, RecordingPlayback.Clock(line.Start) + "   " + line.Label,
                            WrappedButton, GUILayout.MinWidth(0)) && i != soundPreview.Index)
                        {
                            soundPreview.Select(i);
                            SelectSegment(i);
                        }
                    }
                    break;
            }
        }

        private string WorkspaceHint()
        {
            switch (materialView)
            {
                case MaterialView.Map: return materialPreview ? "전체 배치 미리보기 · 실제 발견 범위와 실시간 관측은 테스트 시작에서 확인하세요." :
                    "자료에서 장소를 빈 칸으로, 인물·물건을 방으로 드래그하세요. 통로는 두 방을 차례로 선택합니다. Alt+클릭으로 통로 삭제";
                case MaterialView.Drawing: return materialPreview ? "부위를 클릭하면 설명이 표시됩니다." :
                    "드래그로 추가 · 부위 클릭으로 선택 · 우클릭으로 행동 만들기 · 오른쪽에서 세부 편집";
                case MaterialView.Recording: return "파형에서 구간 선택 · 미리보기에서 음성 없이 재생 · 화자는 목소리 특징으로 표시";
                case MaterialView.Photo: return materialPreview ? "휠로 확대 · 드래그로 이동 · 클릭으로 판독 후보 확인 · 실제 조건은 테스트 시작에서 확인하세요." :
                    "응답 선택 후 사진을 드래그해 판독 영역을 지정하세요. 새 영역은 + 로 추가합니다.";
                default: return "자료 더블클릭으로 편집 · 포트 연결 · 우클릭 드래그 이동 · 빈 공간 더블클릭 상위로 · Ctrl+C/V · Alt+클릭 선 삭제";
            }
        }
    }
}
