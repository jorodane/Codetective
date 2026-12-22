using System;
using System.IO;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Codetective.CaseEditor
{
    [ScriptedImporter(1, "codecase")]
    public sealed class CodeCaseImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            CodeCaseAsset asset = ScriptableObject.CreateInstance<CodeCaseAsset>();
            asset.SetSource(File.ReadAllText(context.assetPath));
            try
            {
                CodeCaseDocument document = asset.Read();
                asset.name = string.IsNullOrWhiteSpace(document.title) ? Path.GetFileNameWithoutExtension(context.assetPath) : document.title;
            }
            catch (CommandException error) { context.LogImportError(error.Message); }
            context.AddObjectToAsset("case", asset);
            context.SetMainObject(asset);
        }

        [OnOpenAsset]
        public static bool OpenAsset(int instanceId, int line)
        {
            UnityEngine.Object opened = EditorUtility.InstanceIDToObject(instanceId);
            if (opened is TerminalConversationAsset conversation)
            {
                CodeCaseWindow.Open(conversation);
                return true;
            }
            if (opened is ScriptableObject consultation && CodeCaseWindow.CanOpenConsultationAsset(consultation))
            {
                CodeCaseWindow.OpenConsultation(consultation);
                return true;
            }
            CodeCaseAsset asset = opened as CodeCaseAsset;
            if (asset == null) return false;
            CodeCaseWindow.Open(asset);
            return true;
        }

        internal static WorldDefinition PreviewWorld(string guid) => string.IsNullOrEmpty(guid) ? null :
            AssetDatabase.LoadAssetAtPath<WorldDefinition>(AssetDatabase.GUIDToAssetPath(guid));

        internal static string WriteCaseFile(string path, CodeCaseDocument document, string originalSource = null)
        {
            if (string.IsNullOrEmpty(path) || (originalSource != null && !File.Exists(path)))
                throw new CommandException("원래 케이스 파일을 찾을 수 없습니다.");
            if (originalSource != null && File.ReadAllText(path) != originalSource)
                throw new CommandException("케이스 파일이 다른 곳에서 수정됐습니다. 다시 열어 변경을 확인하세요.");

            string json = JsonUtility.ToJson(document, true);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json);
                if (originalSource == null) File.Move(temporary, path);
                else File.Replace(temporary, path, null);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return json;
        }
    }

    [CustomEditor(typeof(CodeCaseImporter))]
    internal sealed class CodeCaseImporterInspector : ScriptedImporterEditor
    {
        private CodeCaseSettingsDraft localDraft;
        private string localSource, error;
        private bool localChanges;

        public override bool showImportedObject => false;
        protected override bool needsApplyRevert => false;

        public override void OnDisable()
        {
            if (localDraft != null) DestroyImmediate(localDraft);
            base.OnDisable();
        }

        public override void OnInspectorGUI()
        {
            if (target is not CodeCaseImporter importer) return;
            CodeCaseAsset asset = AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(importer.assetPath);
            if (asset == null) return;
            try
            {
                CodeCaseWindow editor = CodeCaseWindow.Editing(asset);
                if (editor != null && !localChanges)
                {
                    using (var data = new SerializedObject(editor))
                        if (DrawSettings(data)) editor.SettingsChanged();
                    using (new EditorGUI.DisabledScope(!editor.hasUnsavedChanges))
                        if (GUILayout.Button("케이스 저장"))
                        {
                            editor.SaveChanges();
                            error = editor.SettingsError;
                        }
                }
                else DrawLocalSettings(asset, editor);
            }
            catch (CommandException problem) { EditorGUILayout.HelpBox(problem.Message, MessageType.Error); }
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (GUILayout.Button("케이스 편집기에서 열기")) CodeCaseWindow.Open(asset);
            if (GUILayout.Button("조사 보고서 편집")) CodeCaseWindow.OpenReport(asset);
        }

        private void DrawLocalSettings(CodeCaseAsset asset, CodeCaseWindow editor)
        {
            if (localDraft == null)
            {
                localDraft = CreateInstance<CodeCaseSettingsDraft>();
                localDraft.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave;
            }
            if (localDraft.document == null || (!localChanges && localSource != asset.Source)) Reload(asset);
            using (var data = new SerializedObject(localDraft))
                if (DrawSettings(data)) localChanges = true;

            using (new EditorGUI.DisabledScope(!localChanges))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("되돌리기")) Reload(asset);
                if (GUILayout.Button(editor == null ? "설정 적용" : "편집 중인 케이스에 적용"))
                {
                    try
                    {
                        if (editor != null)
                        {
                            editor.ApplySettings(localDraft.document, localSource);
                            localSource = null;
                        }
                        else localSource = CodeCaseImporter.WriteCaseFile(AssetDatabase.GetAssetPath(asset), localDraft.document, localSource);
                        localChanges = false;
                        error = "";
                    }
                    catch (Exception problem) { error = problem.Message; }
                }
            }
        }

        private void Reload(CodeCaseAsset asset)
        {
            localDraft.document = asset.Read();
            localSource = asset.Source;
            localChanges = false;
            error = "";
        }

        private static bool DrawSettings(SerializedObject data)
        {
            data.Update();
            SerializedProperty fields = data.FindProperty("document");
            SerializedProperty title = fields.FindPropertyRelative("title");
            string name = EditorGUILayout.TextField("케이스 이름", title.stringValue);
            if (name != title.stringValue) title.stringValue = name;
            SerializedProperty worldGuid = fields.FindPropertyRelative("previewWorldGuid");
            WorldDefinition world = CodeCaseImporter.PreviewWorld(worldGuid.stringValue);
            var selected = (WorldDefinition)EditorGUILayout.ObjectField("테스트용 공용 세계", world, typeof(WorldDefinition), false);
            if (selected != world)
                worldGuid.stringValue = selected == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(selected));
            else if (world == null && !string.IsNullOrEmpty(worldGuid.stringValue) && GUILayout.Button("누락된 공용 세계 참조 해제"))
                worldGuid.stringValue = "";
            EditorGUILayout.LabelField("초기 조건과 상태", EditorStyles.boldLabel);
            SerializedProperty state = fields.FindPropertyRelative("initialState");
            EditorGUILayout.PropertyField(state.FindPropertyRelative("triggers"), new GUIContent("트리거"), true);
            EditorGUILayout.PropertyField(state.FindPropertyRelative("quests"), new GUIContent("퀘스트 상태"), true);
            EditorGUILayout.PropertyField(state.FindPropertyRelative("withdrawEvidence"), new GUIContent("회수할 증거"), true);
            EditorGUILayout.PropertyField(state.FindPropertyRelative("releaseReferences"), new GUIContent("해제할 치환 참조"), true);
            EditorGUILayout.PropertyField(fields.FindPropertyRelative("initialObservations"), new GUIContent("초기 관측 정보"), true);
            EditorGUILayout.PropertyField(fields.FindPropertyRelative("translations"), new GUIContent("번역 문구"), true);
            return data.ApplyModifiedProperties();
        }
    }
}
