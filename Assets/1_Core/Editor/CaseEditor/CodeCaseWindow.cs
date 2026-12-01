using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow : EditorWindow
    {
        [SerializeField] private CodeCaseDocument document;
        [SerializeField] private string assetGuid, savedSource;
        [SerializeField] private WorldDefinition sharedWorld;
        [SerializeField] private string selectedNode = "", selectedObject = "";
        [SerializeField] private List<string> selectedNodes = new List<string>();
        [SerializeField] private int tab;
        [SerializeField] private float sidebarWidth;

        private string status;
        private MessageType statusType;
        private KernelRuntime preview;
        private CodeCaseCompiler previewGraph;
        private KernelSnapshot checkpoint;
        private Vector2 inspectorScroll;
        private CodeCaseBranchPlan branchPlan;
        private bool UsesMailGraph => document.EntryMail != null;
        private bool UsesActionFlow => document.UsesActionFlow;
        private CodeCaseBranchPlan BranchPlan => branchPlan ??= BuildBranchPlan();

        [MenuItem("Tools/Codetective/Case Editor")]
        public static void ShowEditor() => GetWindow<CodeCaseWindow>("Case Editor");

        public static void Open(CodeCaseAsset asset)
        {
            CodeCaseWindow window = GetWindow<CodeCaseWindow>("Case Editor");
            window.OpenAsset(asset);
            window.Focus();
        }

        private void OnEnable()
        {
            minSize = new Vector2(900, 530);
            wantsMouseMove = true;
            saveChangesMessage = "편집한 .codecase 파일을 저장할까요?";
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable() => Undo.undoRedoPerformed -= OnUndoRedo;

        private void OnGUI()
        {
            DrawToolbar();
            if (document == null)
            {
                GUILayout.Space(18);
                EditorGUILayout.HelpBox(".codecase 파일을 만들거나 프로젝트에서 열어 편집할 수 있어요.", MessageType.Info);
                if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
                return;
            }

            const float top = 23, footer = 29, dividerWidth = 6, minSidebarWidth = 280, minGraphWidth = 300;
            float maxSidebarWidth = Mathf.Max(minSidebarWidth, position.width - minGraphWidth - dividerWidth);
            float inspectorWidth = Mathf.Clamp(sidebarWidth > 0 ? sidebarWidth : position.width * 0.33f, minSidebarWidth, maxSidebarWidth);
            float contentHeight = Mathf.Max(20, position.height - top - footer);
            Rect graph = new Rect(0, top, position.width - inspectorWidth - dividerWidth, contentHeight);
            Rect divider = new Rect(graph.xMax, top, dividerWidth, contentHeight);
            DrawSidebarDivider(divider, minSidebarWidth, maxSidebarWidth);
            DrawCanvas(graph);
            DrawInspector(new Rect(divider.xMax, top, inspectorWidth, contentHeight));

            Rect bottom = new Rect(0, position.height - footer, position.width, footer);
            EditorGUI.DrawRect(bottom, new Color(0.15f, 0.17f, 0.19f));
            GUI.Label(new Rect(10, bottom.y + 4, bottom.width - 20, 20),
                string.IsNullOrEmpty(status) ? "드래그 다중 선택 · Delete 삭제 · 휠 확대 · 가운데 버튼 이동 · 포트에서 연결" : status,
                statusType == MessageType.Error ? EditorStyles.wordWrappedLabel : EditorStyles.miniLabel);
        }

        private void DrawSidebarDivider(Rect divider, float minimum, float maximum)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            Event input = Event.current;
            bool hovered = divider.Contains(input.mousePosition);
            bool draggingDivider = GUIUtility.hotControl == control;
            EditorGUIUtility.AddCursorRect(divider, MouseCursor.ResizeHorizontal);
            if (input.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(divider, new Color(0.13f, 0.15f, 0.17f));
                EditorGUI.DrawRect(new Rect(divider.center.x - 0.5f, divider.y, 1, divider.height),
                    hovered || draggingDivider ? new Color(0.40f, 0.67f, 0.77f) : new Color(0.23f, 0.27f, 0.29f));
            }
            switch (input.GetTypeForControl(control))
            {
                case EventType.MouseDown when hovered && input.button == 0:
                    GUIUtility.hotControl = control;
                    canvasFocused = false;
                    input.Use();
                    break;
                case EventType.MouseDrag when draggingDivider:
                    sidebarWidth = Mathf.Clamp(position.width - input.mousePosition.x - divider.width * 0.5f, minimum, maximum);
                    input.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when draggingDivider && input.button == 0:
                    GUIUtility.hotControl = 0;
                    input.Use();
                    break;
                case EventType.MouseMove:
                    Repaint();
                    break;
            }
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("새 케이스", EditorStyles.toolbarButton)) NewDocument();
                CodeCaseAsset active = string.IsNullOrEmpty(assetGuid) ? null : AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(AssetDatabase.GUIDToAssetPath(assetGuid));
                CodeCaseAsset opened = (CodeCaseAsset)EditorGUILayout.ObjectField(active, typeof(CodeCaseAsset), false, GUILayout.Width(180));
                if (opened != null && opened != active) OpenAsset(opened);
                using (new EditorGUI.DisabledScope(document == null))
                {
                    if (GUILayout.Button("저장", EditorStyles.toolbarButton)) SaveChanges();
                    if (GUILayout.Button("화면 맞추기", EditorStyles.toolbarButton)) frameGraph = true;
                    if (GUILayout.Button("검증", EditorStyles.toolbarButton)) ValidateDocument();
                    if (GUILayout.Button("테스트 시작", EditorStyles.toolbarButton)) StartPreview();
                }
                GUILayout.FlexibleSpace();
                if (document != null) GUILayout.Label(document.title + (hasUnsavedChanges ? " *" : ""), EditorStyles.miniBoldLabel);
            }
        }

        private void NewDocument()
        {
            if (!CanSwitchDocument()) return;
            string path = EditorUtility.SaveFilePanelInProject("새 케이스 파일", "NewCase", "codecase", "케이스를 저장할 프로젝트 폴더를 고르세요.");
            if (string.IsNullOrEmpty(path)) return;
            Guard(() =>
            {
                if (File.Exists(path)) throw new CommandException("새 케이스에는 사용 중이지 않은 파일 이름을 지정하세요.");
                var draft = new CodeCaseDocument { id = NewId("case"), title = Path.GetFileNameWithoutExtension(path) };
                draft.nodes.Add(new CaseNode { id = "mail", title = "메일 수신", kind = CaseNodeKind.Mail, mail = new CaseMail { subject = draft.title } });
                WriteFile(path, JsonUtility.ToJson(draft, true));
                LoadAsset(AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(path));
            });
        }

        private void OpenAsset(CodeCaseAsset asset)
        {
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            if (assetGuid == guid && document != null && savedSource == asset.Source) return;
            if (CanSwitchDocument()) Guard(() => LoadAsset(asset));
        }

        private void LoadAsset(CodeCaseAsset asset)
        {
            if (asset == null) throw new CommandException("프로젝트에서 .codecase 파일을 가져올 수 없습니다.");
            CodeCaseDocument next = asset.Read();
            Undo.ClearUndo(this);
            document = next;
            assetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            savedSource = asset.Source;
            ClearSelection();
            selectedObject = connecting = "";
            showObjectDetails = false;
            selectedField = "";
            objectSections.Clear();
            inspectorScroll = Vector2.zero;
            dictionaryDrafts.Clear();
            activeText = null;
            tab = UsesMailGraph ? 1 : 0;
            if (UsesMailGraph) SelectNode(next.EntryMail);
            hasUnsavedChanges = false;
            focusEntry = UsesActionFlow;
            frameGraph = !focusEntry;
            branchPlan = null;
            StopPreview();
            status = "";
            Repaint();
        }

        private bool CanSwitchDocument()
        {
            if (!hasUnsavedChanges) return true;
            int choice = EditorUtility.DisplayDialogComplex("케이스 변경", saveChangesMessage, "저장", "취소", "변경 취소");
            if (choice == 0) { SaveChanges(); return !hasUnsavedChanges; }
            return choice == 2;
        }

        public override void SaveChanges()
        {
            if (document == null) return;
            Guard(() =>
            {
                string path = AssetDatabase.GUIDToAssetPath(assetGuid);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new CommandException("원래 케이스 파일을 찾을 수 없습니다.");
                if (File.ReadAllText(path) != savedSource) throw new CommandException("케이스 파일이 다른 곳에서 수정됐습니다. 다시 열어 변경을 확인하세요.");
                string json = JsonUtility.ToJson(document, true);
                WriteFile(path, json);
                savedSource = json;
                base.SaveChanges();
                SetStatus("케이스 저장 완료");
            });
        }

        public override void DiscardChanges()
        {
            string path = AssetDatabase.GUIDToAssetPath(assetGuid);
            if (!string.IsNullOrEmpty(path)) Guard(() => LoadAsset(AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(path)));
            base.DiscardChanges();
        }

        private static void WriteFile(string path, string json)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }

        private static string NewId(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N");
        private CaseNode Node(string id) => document.nodes.FirstOrDefault(node => node != null && node.id == id);
        private void Change(string undo, Action change)
        {
            Undo.RecordObject(this, undo);
            change();
            Edited();
        }

        private void Edited(bool affectsRules = true)
        {
            hasUnsavedChanges = true;
            if (affectsRules)
            {
                branchPlan = null;
                StopPreview();
            }
            status = "";
            Repaint();
        }

        private void OnUndoRedo()
        {
            if (document == null) return;
            activeText = null;
            dictionaryDrafts.Clear();
            selectedNodes.RemoveAll(id => Node(id) == null);
            if (!selectedNodes.Contains(selectedNode)) selectedNode = selectedNodes.LastOrDefault() ?? "";
            Edited();
        }

        private void ValidateDocument()
        {
            Guard(() =>
            {
                var plan = new CodeCaseCompiler(document);
                CreatePreviewRuntime();
                var warnings = plan.Warnings();
                if (UsesMailGraph)
                    warnings = warnings.Concat(document.nodes.Where(node => !BranchPlan.IsReachable(node))
                        .Select(node => node.DisplayName + " · 배열한 자료와 권한에서 이 노드에 도달할 수 없습니다.")).Distinct().ToArray();
                SetStatus(warnings.Count == 0 ? "자료와 연결 검증 완료" : string.Join(" · ", warnings), warnings.Count == 0 ? MessageType.Info : MessageType.Warning);
            });
        }

        private KernelRuntime CreatePreviewRuntime()
        {
            KernelRuntime runtime = sharedWorld != null ? sharedWorld.CreateRuntime() : ClinicScenario.Create();
            runtime.Language = CommandLocale.Korean;
            CodeCaseCompiler.Install(runtime, new[] { document });
            runtime.CaptureScenarioEntityDefaults();
            return runtime;
        }

        private CodeCaseBranchPlan BuildBranchPlan()
        {
            KernelRuntime catalog = null;
            if (sharedWorld != null)
            {
                try { catalog = sharedWorld.CreateRuntime(); }
                catch (CommandException error) { SetStatus(error.Message, MessageType.Error); }
            }
            return new CodeCaseBranchPlan(document, catalog ?? new KernelRuntime());
        }

        private void SetStatus(string message, MessageType type = MessageType.Info)
        {
            status = message;
            statusType = type;
            Repaint();
        }

        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception error) { SetStatus(error.Message, MessageType.Error); }
        }
    }
}
