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
        private ConsultationMotionAsset[] consultationMotions;
        private ConsultationMotionAsset[] ConsultationMotions => consultationMotions ??= ConsultationMotionAuthoring.RegisteredMotions();

        private void OnProjectChange() { consultationItems = null; consultationMotions = null; Repaint(); }
        private void OnFocus() { consultationMotions = null; }

        private ConsultationMotionAsset MotionById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var matches = ConsultationMotions.Where(motion => motion != null && motion.motionId == id).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private string ConsultationMotionLabel(string id) => string.IsNullOrEmpty(id) ? "기본 자세 / 모션 없음" :
            MotionById(id)?.DisplayName ?? "미등록 모션";

        private static string MotionOption(ConsultationMotionAsset motion) => motion.DisplayName + (motion.IsReady ? "" : " (키프레임 확인)");

        private void ShowConsultationMotionMenu(CaseNode node, Rect anchor)
        {
            consultationMotions = ConsultationMotionAuthoring.RegisteredMotions();
            var menu = new GenericMenu();
            string current = node.consultationLine?.motionId ?? "";
            CodeCaseDocument target = document;
            void Choose(string id)
            {
                if (document != target || Node(node.id) is not CaseNode edited || edited.consultationLine?.motionId == id) return;
                Change("Set consultation motion", () => CodeCaseCardContent.Write(edited, CaseCardField.ConsultationMotion, id), false);
            }
            menu.AddItem(new GUIContent("기본 자세 / 모션 없음"), string.IsNullOrEmpty(current), () => Choose(""));
            foreach (ConsultationMotionAsset motion in ConsultationMotions)
            {
                if (motion == null || MotionById(motion.motionId) != motion) continue;
                string id = motion.motionId;
                menu.AddItem(new GUIContent(MotionOption(motion)), current == id, () => Choose(id));
            }
            if (!ConsultationMotions.Any()) menu.AddDisabledItem(new GUIContent("등록된 상담 모션 없음"));
            if (!string.IsNullOrEmpty(current) && MotionById(current) == null) menu.AddDisabledItem(new GUIContent("현재 모션이 등록되어 있지 않음"));
            menu.DropDown(anchor);
        }

        private void DrawConsultationMotion(SerializedProperty property)
        {
            string id = property.stringValue;
            ConsultationMotionAsset[] motions = ConsultationMotions.Where(motion => motion != null && MotionById(motion.motionId) == motion).ToArray();
            string[] ids = new[] { "" }.Concat(motions.Select(motion => motion.motionId)).ToArray();
            string[] labels = new[] { "기본 자세 / 모션 없음" }.Concat(motions.Select(MotionOption)).ToArray();
            int selected = Array.IndexOf(ids, id ?? "");
            if (selected < 0)
            {
                selected = ids.Length; ids = ids.Append(id).ToArray(); labels = labels.Append("미등록 모션").ToArray();
            }
            int next = EditorGUILayout.Popup("모션", selected, labels);
            if (next >= 0 && next != selected) property.stringValue = ids[next];
            ConsultationMotionAsset motion = MotionById(property.stringValue);
            if (motion != null && !motion.IsReady) EditorGUILayout.HelpBox(motion.bindingError ?? "클립을 확인하세요.", MessageType.Warning);
        }

        // A shared episode can have several visitors. Only offer gestures all
        // of them can perform, and use the booking's actor, not the line's default.
        private VisitorRoutine[] GestureRoutines(CaseNode node)
        {
            var profiles = consultationScenario?.profiles;
            if (profiles == null) return Array.Empty<VisitorRoutine>();
            if (consultationAsset is ConsultationPoolAsset pool)
            {
                var days = (consultationScenario.clinicDays ?? Array.Empty<ClinicDayPlanAsset>())
                    .Concat(consultationScenario.storyVisits ?? Array.Empty<ClinicDayPlanAsset>());
                var bookings = days.Where(day => day != null).SelectMany(day => day.plan?.appointments ?? Array.Empty<PatientAppointment>())
                    .Concat((consultationScenario.mail ?? Array.Empty<StoryMailAsset>())
                        .Select(mail => mail?.message?.reservation?.appointment));
                return bookings.Where(visit => visit != null && visit.episodePoolId == pool.poolId)
                    .Select(visit => visit.profileId).Distinct().Select(id => profiles.Character(id)?.manner.routine).ToArray();
            }
            string profile = Node(node.conversationId)?.visitRules?.profileId;
            return new[] { profiles.Character(profile)?.manner.routine };
        }

        private void DrawOpeningGesture(CaseNode node, SerializedProperty property)
        {
            var options = new GestureChoices("자동");
            options.Add("habit", "고유 말버릇");
            options.Add("still", "말할 때 손짓 생략");
            var routines = GestureRoutines(node);
            if (routines.Length > 0 && routines.All(r => r?.library != null))
            {
                if (routines.Length == 1) options.Add(routines[0].personal, "인물 전용/");
                options.Add((routines[0].library.speaking ?? Array.Empty<VisitorGesture>())
                    .Where(g => g != null && routines.All(r => r.SpeechGesture(g.id) != null)).ToArray(), "공용/");
            }
            options.Draw(EditorGUILayout.GetControlRect(), new GUIContent("첫 몸짓", "첫 구절에서 재생할 손짓입니다. 이후 구절은 자동으로 이어집니다."), property);
        }

        private void ValidateConsultationMotions()
        {
            consultationMotions = ConsultationMotionAuthoring.RegisteredMotions();
            foreach (string id in document.nodes.Where(node => node?.consultationNode == true && node.kind == CaseNodeKind.Dialogue)
                .Select(node => node.consultationLine?.motionId).Where(id => !string.IsNullOrEmpty(id)).Distinct())
            {
                ConsultationMotionAsset motion = MotionById(id);
                if (motion == null) throw new CommandException("등록되지 않았거나 ID가 중복된 상담 모션: " + id);
                ConsultationMotionAuthoring.Refresh(motion, true);
                if (!motion.IsReady || !(motion.speed > 0) || float.IsInfinity(motion.speed))
                    throw new CommandException("상담 모션 · " + motion.DisplayName + " · " + (motion.bindingError ?? "재생 속도를 확인하세요."));
            }
        }
    }
}
