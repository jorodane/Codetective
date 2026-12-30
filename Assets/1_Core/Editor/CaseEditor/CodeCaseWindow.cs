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
        // savedSource tracks external writes. The editable graph may already have
        // been upgraded or generated from a standalone asset when we open it.
        private string cleanDocument;
        private bool pendingLayoutCheck;
        [SerializeField] private WorldDefinition sharedWorld;
        [SerializeField] private string selectedNode = "", selectedObject = "";
        [SerializeField] private List<string> selectedNodes = new List<string>();
        [SerializeField] private float sidebarWidth, browserHeight;
        [SerializeField] private CodeCaseTestWindow testWindow;

        private static CodeCaseWindow openEditor;
        private string status;
        private MessageType statusType;
        private Vector2 inspectorScroll;
        private CodeCaseBranchPlan branchPlan;
        private WorldDefinition PreviewWorld => CodeCaseImporter.PreviewWorld(document.previewWorldGuid);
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
            openEditor = this;
            minSize = new Vector2(900, 580);
            wantsMouseMove = true;
            saveChangesMessage = "편집한 그래프를 저장할까요?";
            Undo.undoRedoPerformed += OnUndoRedo;
            if (document != null && sharedWorld != null && string.IsNullOrEmpty(document.previewWorldGuid))
            {
                document.previewWorldGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(sharedWorld));
            }
            sharedWorld = null;
            if (document != null && (CodeCaseGraphLayout.Upgrade(document) | CodeCaseConversationGraph.Upgrade(document) | CodeCaseReportGraph.UpgradeLegacy(document)))
            {
                branchPlan = null;
                graphOwners = null;
                SetStatus("대화 블럭·카드·답안 구조를 새 형식으로 정리했습니다. 저장하면 반영됩니다.");
            }
            if (document != null && !hasUnsavedChanges) RememberCleanDocument();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            if (openEditor == this) openEditor = null;
        }

        internal static CodeCaseWindow Editing(CodeCaseAsset asset) =>
            openEditor != null && asset != null && openEditor.document != null &&
            openEditor.assetGuid == AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)) ? openEditor : null;

        internal void SettingsChanged() => Edited();
        internal string SettingsError => statusType == MessageType.Error ? status : "";

        internal void ApplySettings(CodeCaseDocument settings, string originalSource)
        {
            if (savedSource != originalSource)
                throw new CommandException("케이스 파일이 변경됐습니다. 설정을 다시 불러오세요.");
            if (SettingsSnapshot(document) != SettingsSnapshot(CodeCaseAsset.Read(originalSource)))
                throw new CommandException("편집기에서 케이스 설정이 변경됐습니다. 설정을 다시 불러오세요.");
            Change("Apply case settings", () => CopySettings(settings, document));
        }

        private static string SettingsSnapshot(CodeCaseDocument source)
        {
            var settings = new CodeCaseDocument();
            CopySettings(source, settings);
            return JsonUtility.ToJson(settings);
        }

        private static void CopySettings(CodeCaseDocument source, CodeCaseDocument destination)
        {
            destination.title = source.title;
            destination.initialState = source.initialState;
            destination.initialObservations = source.initialObservations;
            destination.translations = source.translations;
            destination.previewWorldGuid = source.previewWorldGuid;
        }

        private void OnGUI()
        {
            ResetReferenceDragTarget(Event.current);
            OpenPendingCaptionPopup();
            DrawToolbar();
            if (document == null)
            {
                GUILayout.Space(18);
                EditorGUILayout.HelpBox(".codecase, 터미널 대화, 상담 에셋을 프로젝트에서 열어 편집할 수 있어요.", MessageType.Info);
                if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, statusType);
                return;
            }

            const float top = 47, footer = 29, dividerWidth = 6;
            if (materialView != MaterialView.Graph && materialView != MaterialView.Map &&
                ViewFor(document.objects.Find(o => o?.id == selectedObject)) != materialView) CloseMaterial();
            var header = new Rect(0, top - 24, position.width, 24);
            if (materialView == MaterialView.Graph) DrawGraphBreadcrumbs(header);
            else DrawMaterialHeader(header);
            float contentWidth = Mathf.Max(20, position.width - dividerWidth);
            float minSidebarWidth = Mathf.Min(280, contentWidth * 0.44f);
            float maxSidebarWidth = contentWidth - Mathf.Min(300, contentWidth * 0.56f);
            float inspectorWidth = Mathf.Clamp(sidebarWidth > 0 ? sidebarWidth : position.width * 0.33f, minSidebarWidth, maxSidebarWidth);
            float contentHeight = Mathf.Max(40, position.height - top - footer);
            float workspaceHeight = contentHeight - dividerWidth;
            float minBrowserHeight = Mathf.Min(118, workspaceHeight * 0.40f);
            float maxBrowserHeight = workspaceHeight - Mathf.Min(205, workspaceHeight * 0.60f);
            float assetsHeight = Mathf.Clamp(browserHeight > 0 ? browserHeight : contentHeight * 0.31f, minBrowserHeight, maxBrowserHeight);
            float workspaceWidth = contentWidth - inspectorWidth;
            Rect canvas = new Rect(0, top, workspaceWidth, workspaceHeight - assetsHeight);
            Rect sidebarDivider = new Rect(workspaceWidth, top, dividerWidth, contentHeight);
            Rect browserDivider = new Rect(0, canvas.yMax, workspaceWidth, dividerWidth);
            if (Event.current.type == EventType.MouseDown || Event.current.type == EventType.ContextClick)
            {
                graphClipboardFocus = materialView == MaterialView.Graph && canvas.Contains(Event.current.mousePosition);
                if (Event.current.type == EventType.MouseDown && !graphClipboardFocus) EndInlineEdit();
            }
            DrawDivider(sidebarDivider, MouseCursor.ResizeHorizontal,
                point => sidebarWidth = Mathf.Clamp(position.width - point.x - dividerWidth * 0.5f, minSidebarWidth, maxSidebarWidth));
            DrawDivider(browserDivider, MouseCursor.ResizeVertical,
                point => browserHeight = Mathf.Clamp(position.height - footer - point.y - dividerWidth * 0.5f, minBrowserHeight, maxBrowserHeight));
            bool graph = materialView == MaterialView.Graph;
            if (graph) DrawCanvas(canvas);
            else DrawMaterial(canvas);
            if (pendingLayoutCheck && GUIUtility.hotControl == 0) Edited(false);
            DrawInspector(new Rect(sidebarDivider.xMax, top, inspectorWidth, contentHeight));
            DrawBrowser(new Rect(0, browserDivider.yMax, workspaceWidth, assetsHeight));
            if (graph) HandleGraphClipboard(Event.current, canvas);
            HandleDelete(Event.current);

            Rect bottom = new Rect(0, position.height - footer, position.width, footer);
            EditorGUI.DrawRect(bottom, new Color(0.15f, 0.17f, 0.19f));
            GUI.Label(new Rect(10, bottom.y + 4, bottom.width - 20, 20),
                string.IsNullOrEmpty(status) ? WorkspaceHint() : status,
                statusType == MessageType.Error ? EditorStyles.wordWrappedLabel : EditorStyles.miniLabel);
        }

        private void DrawDivider(Rect divider, MouseCursor cursor, Action<Vector2> resize)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            Event input = Event.current;
            bool hovered = divider.Contains(input.mousePosition);
            bool draggingDivider = GUIUtility.hotControl == control;
            EditorGUIUtility.AddCursorRect(divider, cursor);
            if (input.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(divider, new Color(0.13f, 0.15f, 0.17f));
                Rect line = cursor == MouseCursor.ResizeHorizontal ? new Rect(divider.center.x - 0.5f, divider.y, 1, divider.height) :
                    new Rect(divider.x, divider.center.y - 0.5f, divider.width, 1);
                EditorGUI.DrawRect(line,
                    hovered || draggingDivider ? new Color(0.40f, 0.67f, 0.77f) : new Color(0.23f, 0.27f, 0.29f));
            }
            switch (input.GetTypeForControl(control))
            {
                case EventType.MouseDown when hovered && input.button == 0:
                    GUIUtility.hotControl = control;
                    input.Use();
                    break;
                case EventType.MouseDrag when draggingDivider:
                    resize(input.mousePosition);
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
                UnityEngine.Object active = IsConsultationAsset ? consultationAsset : IsConversationAsset ? conversationAsset : string.IsNullOrEmpty(assetGuid) ? null :
                    AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(AssetDatabase.GUIDToAssetPath(assetGuid));
                UnityEngine.Object opened = EditorGUILayout.ObjectField(active, typeof(ScriptableObject), false, GUILayout.Width(180));
                if (opened != null && opened != active)
                {
                    if (opened is CodeCaseAsset caseAsset) OpenAsset(caseAsset);
                    else if (opened is TerminalConversationAsset dialogueAsset && CanSwitchDocument()) Guard(() => LoadConversationAsset(dialogueAsset));
                    else if (opened is ScriptableObject consultation && CanOpenConsultationAsset(consultation) && CanSwitchDocument())
                        Guard(() => LoadConsultationAsset(consultation));
                }
                using (new EditorGUI.DisabledScope(document == null))
                {
                    if (GUILayout.Button("저장", EditorStyles.toolbarButton)) SaveChanges();
                    if (GUILayout.Button("화면 맞추기", EditorStyles.toolbarButton)) { CloseMaterial(); frameGraph = true; }
                    using (new EditorGUI.DisabledScope(IsStandaloneGraph))
                    {
                        if (GUILayout.Button("보고서", EditorStyles.toolbarButton)) ShowReport();
                    }
                    using (new EditorGUI.DisabledScope(IsConversationAsset))
                        if (GUILayout.Button("테스트 시작", EditorStyles.toolbarButton))
                        {
                            if (IsConsultationAsset) Guard(OpenConsultationPreview);
                            else OpenTestWindow();
                        }
                    if (GUILayout.Button("검증", EditorStyles.toolbarButton)) ValidateDocument();
                }
                GUILayout.FlexibleSpace();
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
                var draft = new CodeCaseDocument { id = NewId("case"), title = Path.GetFileNameWithoutExtension(path),
                    graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };
                draft.nodes.Add(new CaseNode { id = "mail", title = "메일 수신", kind = CaseNodeKind.Mail, mail = new CaseMail { subject = draft.title } });
                CodeCaseImporter.WriteCaseFile(path, draft);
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
            ClearGraphParents();
            conversationAsset = null; conversationAssetBasis = null;
            consultationAsset = null;
            openConversationId = ""; graphOwners = null;
            foldedPhases.Clear();
            phaseView = null;
            document = next;
            graphClipboardFocus = true;
            bool upgraded = CodeCaseGraphLayout.Upgrade(next) | CodeCaseConversationGraph.Upgrade(next) | CodeCaseReportGraph.UpgradeLegacy(next);
            assetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            savedSource = asset.Source;
            ClearSelection();
            connecting = "";
            expandedCollections.Clear();
            inspectorScroll = Vector2.zero;
            ResetBrowser();
            dictionaryDrafts.Clear();
            inlineObjectEditors.Clear();
            pendingCaptionPopup = null;
            if (UsesMailGraph) SelectNode(next.EntryMail);
            RememberCleanDocument();
            focusEntry = UsesActionFlow;
            frameGraph = !focusEntry;
            branchPlan = null;
            status = upgraded ? "대화 블럭/카드/답안 구조를 새 형식으로 정리했습니다. 저장하면 반영됩니다." : "";
            statusType = MessageType.Info;
            Repaint();
        }

        private void HandleDelete(Event input)
        {
            if (materialView != MaterialView.Graph && materialPreview) return;
            if (input.type != EventType.KeyDown || input.keyCode != KeyCode.Delete || EditorGUIUtility.editingTextField || InlineFieldFocused) return;
            if (selectedNodes.Count > 0) DeleteSelection();
            else
            {
                CaseObject item = document.objects.Find(candidate => candidate?.id == selectedObject);
                if (item == null) return;
                Change("Delete case object", () =>
                {
                    document.objects.Remove(item);
                    selectedObject = "";
                });
            }
            input.Use();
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
                if (IsConsultationAsset) SaveConsultationAsset();
                else if (IsConversationAsset) SaveConversationAsset();
                else
                {
                    string path = AssetDatabase.GUIDToAssetPath(assetGuid);
                    savedSource = CodeCaseImporter.WriteCaseFile(path, document, savedSource);
                }
                RememberCleanDocument();
                base.SaveChanges();
                SetStatus(IsConsultationAsset ? "상담 그래프 저장 완료" : IsConversationAsset ? "대화 블럭 저장 완료" : "케이스 저장 완료");
            });
        }

        public override void DiscardChanges()
        {
            string path = AssetDatabase.GUIDToAssetPath(assetGuid);
            if (IsConsultationAsset) Guard(() => LoadConsultationAsset(consultationAsset, keepParents: true));
            else if (IsConversationAsset) Guard(() => LoadConversationAsset(conversationAsset));
            else if (!string.IsNullOrEmpty(path)) Guard(() => LoadAsset(AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(path)));
            base.DiscardChanges();
        }

        private static string NewId(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N");
        private CaseNode Node(string id) => document.nodes.FirstOrDefault(node => node != null && node.id == id);
        private void Change(string undo, Action change, bool affectsRules = true)
        {
            Undo.RecordObject(this, undo);
            change();
            Edited(affectsRules);
        }

        private void RememberCleanDocument()
        {
            cleanDocument = JsonUtility.ToJson(document);
            pendingLayoutCheck = false;
            hasUnsavedChanges = false;
        }

        private void Edited(bool affectsRules = true)
        {
            // Undo callbacks are global, and some inspector fields reapply their
            // current value. Only edits to the document count as unsaved work.
            // During a move/resize compare once on release, not on every pixel.
            pendingLayoutCheck = !affectsRules && Event.current?.type == EventType.MouseDrag;
            hasUnsavedChanges = pendingLayoutCheck || JsonUtility.ToJson(document) != cleanDocument;
            phaseView = null;
            soundPreview = null;
            if (affectsRules) { branchPlan = null; graphOwners = null; }
            status = "";
            Repaint();
        }

        private void OnUndoRedo()
        {
            if (document == null) return;
            ResetMaterialTools();
            graphOwners = null;
            if (!string.IsNullOrEmpty(openConversationId) && Node(openConversationId) == null) LeaveConversation(false);
            inlineObjectEditors.Clear();
            pendingCaptionPopup = null;
            EndInlineEdit();
            dictionaryDrafts.Clear();
            selectedNodes.RemoveAll(id => Node(id) == null);
            if (!selectedNodes.Contains(selectedNode)) selectedNode = selectedNodes.LastOrDefault() ?? "";
            if (!document.objects.Any(item => item?.id == selectedObject) || selectedNodes.Count > 0) selectedObject = "";
            if (selectedNodes.Count > 0 || editingReport) CloseMaterial();
            if (Node(selectedNode) is CaseNode selected && !GraphNodes().Contains(selected)) SelectNode(selected);
            Edited();
        }

        private void ValidateDocument()
        {
            Guard(() =>
            {
                if (IsConversationAsset)
                {
                    CodeCaseConversationGraph.BuildDefinition(document, document.nodes.Single(node => node.kind == CaseNodeKind.Conversation), conversationAssetBasis);
                    SetStatus("대화 단계와 분기 검증 완료");
                    return;
                }
                if (IsConsultationAsset)
                {
                    ValidateConsultationDraft();
                    SetStatus("상담 대사와 응답 분기 검증 완료");
                    return;
                }
                var plan = new CodeCaseCompiler(document);
                CodeCaseTestWindow.CreateRuntime(document, PreviewWorld);
                var warnings = plan.Warnings();
                if (UsesMailGraph)
                    warnings = warnings.Concat(document.nodes.Where(node => !BranchPlan.IsReachable(node))
                        .Select(node => node.DisplayName + " · 배열한 자료와 권한에서 이 노드에 도달할 수 없습니다.")).Distinct().ToArray();
                warnings = warnings.Concat(BranchPlan.ReportWarnings()).Distinct().ToArray();
                SetStatus(warnings.Count == 0 ? "자료와 연결 및 보고서 검증 완료" : string.Join(" · ", warnings), warnings.Count == 0 ? MessageType.Info : MessageType.Warning);
            });
        }

        private void OpenTestWindow(string command = null)
        {
            if (testWindow == null)
            {
                testWindow = CreateInstance<CodeCaseTestWindow>();
                testWindow.Show();
            }
            testWindow.OpenCase(JsonUtility.ToJson(document), PreviewWorld, selectedNode, command);
            testWindow.Focus();
        }

        private CodeCaseBranchPlan BuildBranchPlan()
        {
            KernelRuntime catalog = null;
            WorldDefinition world = PreviewWorld;
            if (world != null)
            {
                try { catalog = world.CreateRuntime(); }
                catch (CommandException error) { SetStatus(error.Message, MessageType.Error); }
            }
            return new CodeCaseBranchPlan(document, catalog ?? (IsStandaloneGraph ? ClinicScenario.Create() : new KernelRuntime()));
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
