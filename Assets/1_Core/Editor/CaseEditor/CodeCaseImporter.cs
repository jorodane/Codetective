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
            CodeCaseAsset asset = EditorUtility.InstanceIDToObject(instanceId) as CodeCaseAsset;
            if (asset == null) return false;
            CodeCaseWindow.Open(asset);
            return true;
        }
    }

    [CustomEditor(typeof(CodeCaseAsset))]
    internal sealed class CodeCaseAssetInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            try
            {
                CodeCaseDocument document = ((CodeCaseAsset)target).Read();
                EditorGUILayout.LabelField(document.id, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("자료 " + document.objects.Count + "개 · 노드 " + document.nodes.Count + "개");
            }
            catch (CommandException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
            if (GUILayout.Button("케이스 편집기에서 열기")) CodeCaseWindow.Open((CodeCaseAsset)target);
        }
    }
}
