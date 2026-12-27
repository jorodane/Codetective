using System;
using System.IO;
using System.Linq;
using Codetective.Gameplay;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Codetective.CaseEditor
{
    [InitializeOnLoad]
    internal static class ConsultationMotionAuthoring
    {
        private static bool refreshQueued;

        static ConsultationMotionAuthoring()
        {
            AnimationUtility.onCurveWasModified += (_, __, ___) => QueueRefresh();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode) RefreshAll();
            };
            QueueRefresh();
        }

        internal static T[] Assets<T>() where T : ScriptableObject => AssetDatabase.FindAssets("t:" + typeof(T).Name)
            .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(asset => asset != null).Distinct().ToArray();

        internal static ConsultationMotionAsset[] RegisteredMotions() => Assets<DialoguePresentationDefinition>()
            .SelectMany(library => library.motions ?? Array.Empty<ConsultationMotionAsset>())
            .Where(motion => motion != null).Distinct().OrderBy(motion => motion.DisplayName, StringComparer.CurrentCulture).ToArray();

        internal static void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            EditorApplication.delayCall += () =>
            {
                refreshQueued = false;
                if (!EditorApplication.isPlayingOrWillChangePlaymode) RefreshAll();
            };
        }

        internal static void RefreshAll()
        { foreach (ConsultationMotionAsset motion in Assets<ConsultationMotionAsset>()) Refresh(motion, true); }

        internal static void Refresh(ConsultationMotionAsset motion, bool save = false)
        {
            if (motion == null) return;
            var clip = motion.clip;
            float duration = clip != null ? clip.length : 0;
            string error = "";
            var curves = new System.Collections.Generic.List<ConsultationMotionCurve>();
            if (clip == null) error = "상담소 Animation Clip을 지정하세요.";
            else if (AnimationUtility.GetObjectReferenceCurveBindings(clip).Length > 0 || AnimationUtility.GetAnimationEvents(clip).Length > 0)
                error = "상담 모션은 Transform 트랙만 사용합니다. 오브젝트 교체 및 Animation Event는 지원하지 않습니다.";
            else
            {
                foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
                {
                    if (binding.type != typeof(Transform) || string.IsNullOrEmpty(binding.path) ||
                        !ConsultationMotionCurve.TryChannel(binding.propertyName, out ConsultationMotionChannel channel))
                    { error = "상담소의 하위 Transform만 애니메이션으로 지정할 수 있습니다: " + binding.path + " / " + binding.propertyName; break; }
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, binding);
                    if (curve == null || curve.length == 0) continue;
                    if (curve.keys.Any(key => float.IsNaN(key.value) || float.IsInfinity(key.value)))
                    { error = "유효하지 않은 키프레임: " + binding.path; break; }
                    curves.Add(new ConsultationMotionCurve { path = binding.path, channel = channel, curve = curve });
                }
                if (string.IsNullOrEmpty(error) && curves.Count == 0) error = "공용 리그나 주변 소품의 Transform 키프레임을 추가하세요.";
                if (string.IsNullOrEmpty(error) && curves.GroupBy(curve => curve.path).Any(group =>
                    group.Select(curve => curve.channel).Distinct().Count() != group.Count() ||
                    group.Any(curve => (int)curve.channel >= 3 && (int)curve.channel <= 6) &&
                    group.Any(curve => (int)curve.channel >= 7 && (int)curve.channel <= 9)))
                    error = "같은 대상에 Euler 회전과 Quaternion 회전을 함께 지정하거나 동일한 속성을 중복해서 지정할 수 없습니다.";
            }
            ConsultationMotionCurve[] baked = string.IsNullOrEmpty(error) ? curves.OrderBy(curve => curve.path, StringComparer.Ordinal)
                .ThenBy(curve => curve.channel).ToArray() : Array.Empty<ConsultationMotionCurve>();
            ConsultationMotionCurve[] previous = motion.curves ?? Array.Empty<ConsultationMotionCurve>();
            bool changed = motion.duration != duration || (motion.bindingError ?? "") != error || previous.Length != baked.Length ||
                !previous.Zip(baked, SameCurve).All(same => same);
            if (!changed) return;
            motion.duration = duration; motion.bindingError = error; motion.curves = baked;
            EditorUtility.SetDirty(motion);
            if (save) AssetDatabase.SaveAssetIfDirty(motion);
        }

        private static bool SameCurve(ConsultationMotionCurve a, ConsultationMotionCurve b) => a != null && b != null &&
            a.path == b.path && a.channel == b.channel && a.curve != null && b.curve != null &&
            a.curve.preWrapMode == b.curve.preWrapMode && a.curve.postWrapMode == b.curve.postWrapMode && a.curve.keys.SequenceEqual(b.curve.keys);

        internal static void Register(DialoguePresentationDefinition library, ConsultationMotionAsset motion)
        {
            if (library == null || motion == null) return;
            ConsultationMotionAsset[] items = library.motions ?? Array.Empty<ConsultationMotionAsset>();
            if (items.Contains(motion)) return;
            Undo.RecordObject(library, "Register consultation motion");
            library.motions = items.Append(motion).ToArray();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
        }

        [MenuItem("Assets/Codetective/Register Consultation Motion", true)]
        private static bool CanRegisterClip() => Selection.activeObject is AnimationClip && AssetDatabase.Contains(Selection.activeObject);

        [MenuItem("Assets/Codetective/Register Consultation Motion")]
        private static void RegisterClip()
        {
            if (!(Selection.activeObject is AnimationClip clip)) return;
            ConsultationMotionAsset motion = Assets<ConsultationMotionAsset>().FirstOrDefault(item => item.clip == clip);
            if (motion == null)
            {
                string source = AssetDatabase.GetAssetPath(clip);
                string path = AssetDatabase.GenerateUniqueAssetPath(Path.Combine(Path.GetDirectoryName(source) ?? "Assets",
                    clip.name + "_Motion.asset").Replace('\\', '/'));
                motion = ScriptableObject.CreateInstance<ConsultationMotionAsset>();
                motion.clip = clip; motion.displayName = clip.name;
                Refresh(motion);
                AssetDatabase.CreateAsset(motion, path);
            }
            else Refresh(motion);
            DialoguePresentationDefinition[] libraries = Assets<DialoguePresentationDefinition>();
            if (libraries.Length == 1) Register(libraries[0], motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            Selection.activeObject = motion; EditorGUIUtility.PingObject(motion);
        }
    }

    internal sealed class ConsultationMotionImportWatcher : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Concat(deleted).Concat(moved).Concat(movedFrom).Any(path =>
                path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))) ConsultationMotionAuthoring.QueueRefresh();
        }
    }

    internal sealed class ConsultationMotionBuildPreparation : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;
        public void OnPreprocessBuild(BuildReport report) => ConsultationMotionAuthoring.RefreshAll();
    }

    [CustomEditor(typeof(ConsultationMotionAsset))]
    internal sealed class ConsultationMotionAssetInspector : UnityEditor.Editor
    {
        private DialoguePresentationDefinition library;

        public override void OnInspectorGUI()
        {
            var motion = (ConsultationMotionAsset)target;
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("displayName"), new GUIContent("이름"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("clip"), new GUIContent("상담소 애니메이션"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("playback"), new GUIContent("재생 방식"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("relativeEuler"), new GUIContent("현재 자세 기준 회전 (Euler)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("speed"), new GUIContent("재생 속도"));
            if (serializedObject.ApplyModifiedProperties()) ConsultationMotionAuthoring.Refresh(motion);
            EditorGUILayout.LabelField("ID", motion.motionId, EditorStyles.miniLabel);
            if (motion.IsReady) EditorGUILayout.LabelField("길이 / 대상", motion.duration.ToString("0.##") + "초 / " +
                motion.curves.Select(curve => curve.path).Distinct().Count() + "개");
            else EditorGUILayout.HelpBox(motion.bindingError ?? "애니메이션을 지정하세요.", MessageType.Warning);
            DialoguePresentationDefinition[] libraries = ConsultationMotionAuthoring.Assets<DialoguePresentationDefinition>();
            if (library == null && libraries.Length == 1) library = libraries[0];
            library = (DialoguePresentationDefinition)EditorGUILayout.ObjectField("상담 모션 목록", library, typeof(DialoguePresentationDefinition), false);
            bool registered = library != null && (library.motions ?? Array.Empty<ConsultationMotionAsset>()).Contains(motion);
            using (new EditorGUI.DisabledScope(library == null || registered))
                if (GUILayout.Button(registered ? "등록됨" : "상담 모션 목록에 등록")) ConsultationMotionAuthoring.Register(library, motion);
            if (library != null && (library.motions ?? Array.Empty<ConsultationMotionAsset>()).Any(other => other != null && other != motion && other.motionId == motion.motionId))
            {
                EditorGUILayout.HelpBox("같은 ID의 모션이 이미 등록되어 있습니다. 복제한 모션이라면 새 ID를 발급하세요.", MessageType.Error);
                if (GUILayout.Button("복제본에 새 ID 발급"))
                { Undo.RecordObject(motion, "Assign consultation motion ID"); motion.motionId = "motion_" + Guid.NewGuid().ToString("N"); EditorUtility.SetDirty(motion); }
            }
        }
    }
}
