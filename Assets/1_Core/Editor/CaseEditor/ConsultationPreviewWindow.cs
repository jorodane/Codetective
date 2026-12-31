using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private void OpenConsultationPreview()
        {
            ValidateConsultationDraft();
            PatientAppointment[] visits;
            if (consultationAsset is ConsultationPoolAsset)
                visits = CodeCaseConsultationGraph.BuildPool(document).Select(episode => new PatientAppointment
                    { id = episode.id, title = episode.id, entryLineId = episode.entryLineId, dialogue = episode.lines }).ToArray();
            else
            {
                var original = consultationAsset is ClinicDayPlanAsset day ? day.plan.appointments :
                    new[] { ((StoryMailAsset)consultationAsset).message.reservation.appointment };
                visits = CodeCaseConsultationGraph.BuildAppointments(document, original);
            }
            var selected = Node(InsideConversation ? openConversationId : selectedNode);
            if (!string.IsNullOrEmpty(selected?.consultationPoolId))
            {
                OpenLinkedConsultationPool(selected.consultationPoolId, selected.id);
                return;
            }
            visits = visits.Where(v => string.IsNullOrEmpty(v.episodePoolId)).ToArray();
            if (visits.Length == 0) throw new CommandException("무작위 상담은 연결된 에피소드 모음에서 테스트하세요.");
            var labels = visits.SelectMany(v => v.dialogue).SelectMany(line => line.responseRoutes)
                .Where(r => r.exchange != ConsultationExchange.None).GroupBy(r => r.itemId)
                .ToDictionary(g => g.Key, g => ExchangeItems(g.First().exchange)[g.Key].Split('/').Last().Trim());
            var supplies = ConsultationSupplies();
            foreach (var item in supplies) labels[item.Key] = item.Value.Split('/').Last().Trim();
            var window = GetWindow<ConsultationPreviewWindow>("상담 테스트");
            window.Open(visits, selected?.consultationKey, labels, supplies.Keys.ToArray());
        }
    }

    // Runs the same choice checks and clock as the game, on a detached copy.
    internal sealed class ConsultationPreviewWindow : EditorWindow
    {
        private PatientAppointment[] visits;
        private Dictionary<string, string> labels;
        private int selected;
        private KernelRuntime preview;
        private string error, reaction;
        private string[] supplyIds;
        private int supplyIndex;
        private Vector2 scroll;
        private GUIStyle button;

        internal void Open(PatientAppointment[] sources, string current, Dictionary<string, string> itemLabels, string[] supplies)
        {
            minSize = new Vector2(340, 320);
            visits = sources;
            labels = itemLabels;
            supplyIds = new[] { KernelRuntime.GuestCoffeeId, "desk.paper" }.Concat(supplies).ToArray();
            supplyIndex = 0;
            labels[KernelRuntime.GuestCoffeeId] = "커피";
            labels["desk.paper"] = "신문";
            StartVisit(Math.Max(0, Array.FindIndex(visits, v => v.id == current)));
            Focus();
        }

        private void StartVisit(int index)
        {
            selected = index;
            scroll = Vector2.zero;
            preview = null;
            error = "";
            reaction = "";
            try
            {
                preview = CodeCaseConsultationGraph.Preview(visits[index], id => labels[id]);
                foreach (var id in supplyIds.Skip(2))
                    if (!preview.IsClinicSupply(id)) preview.RegisterClinicSupply(id, labels[id]);
            }
            catch (CommandException problem) { error = problem.Message; }
        }

        private void OnGUI()
        {
            if (visits == null) { EditorGUILayout.HelpBox("상담 그래프에서 테스트를 다시 시작하세요.", MessageType.Info); return; }
            button ??= new GUIStyle(GUI.skin.button) { wordWrap = true, fixedHeight = 0 };
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                int next = EditorGUILayout.Popup(selected, visits.Select(v => v.patientName + " · " + v.title).ToArray(), EditorStyles.toolbarPopup);
                if (next != selected || GUILayout.Button("처음부터", EditorStyles.toolbarButton)) StartVisit(next);
            }
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (preview == null) return;
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = view.scrollPosition;
                try { DrawVisit(); }
                catch (CommandException problem) { error = problem.Message; }
            }
        }

        private void DrawVisit()
        {
            var active = preview.CurrentAppointment;
            var visit = active ?? preview.DailyAppointments.Single();
            EditorGUILayout.LabelField(visit.patientName + "   /   " + preview.ClockText, EditorStyles.boldLabel);
            var line = preview.CurrentConsultation;
            if (line != null)
            {
                if ((uint)line.emotion < CodeCaseWindow.ExpressionLabels.Length)
                    EditorGUILayout.LabelField("표정", CodeCaseWindow.ExpressionLabels[(int)line.emotion]);
                if (!string.IsNullOrEmpty(line.motionId)) EditorGUILayout.LabelField("모션", line.motionId);
                EditorGUILayout.HelpBox(ObjectReferenceText.PlainText(line.sentence), MessageType.None);
                using (new EditorGUILayout.HorizontalScope())
                {
                    supplyIndex = EditorGUILayout.Popup(supplyIndex, supplyIds.Select(id => labels[id]).ToArray());
                    string id = supplyIds[supplyIndex];
                    using (new EditorGUI.DisabledScope(preview.IsClinicSupply(id) && !preview.SupplyAvailable(id)))
                        if (GUILayout.Button("건네기", GUILayout.Width(68)))
                            reaction = preview.OfferToGuest(id).Reply;
                }
                if (!string.IsNullOrEmpty(reaction)) EditorGUILayout.HelpBox(reaction, MessageType.Info);
                for (int i = 0; i < line.ResponseCount; i++)
                {
                    var route = ConsultationFlow.Route(line, i);
                    if (route?.exchange == ConsultationExchange.ToGuest && preview.CanReceiveNewItem(route.itemId) &&
                        GUILayout.Button("책상에 놓기 · " + labels[route.itemId], button))
                        preview.ReceiveNewItem(route.itemId);
                    string held = route?.exchange == ConsultationExchange.ToGuest ? route.itemId : null;
                    using (new EditorGUI.DisabledScope(preview.ConsultationChoiceDenial(i, held) != null))
                        if (GUILayout.Button(preview.ConsultationChoiceCaption(i, held), button))
                        {
                            reaction = "";
                            preview.ReplyToConsultationChoice(i, held);
                            return;
                        }
                }
                if (line.ResponseCount == 0 && GUILayout.Button("다음 대사")) { reaction = ""; preview.Reply(); }
                if (GUILayout.Button("제한 시간까지 진행")) preview.Tick(visit.endMinute - preview.Minute);
            }
            else if (active != null)
            {
                if (visit.phase == VisitPhase.Arriving)
                    foreach (string flag in visits[selected].dialogue.SelectMany(l => l.reactions).Select(r => r.trigger).Distinct())
                    {
                        bool before = preview.GetTrigger(flag);
                        bool after = EditorGUILayout.ToggleLeft("이전 기록 · " + flag, before);
                        if (before != after) preview.SetTrigger(flag, after);
                    }
                EditorGUILayout.HelpBox(preview.VisitPresentationText, MessageType.None);
                if (GUILayout.Button("다음")) preview.AdvanceVisitPresentation(visit.id, visit.phase);
            }
            else EditorGUILayout.LabelField(visit.outcome == VisitOutcome.Completed ? "상담 완료" : "시간 종료", EditorStyles.boldLabel);
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("상담소의 실물", EditorStyles.boldLabel);
            var items = preview.ClinicItemIds();
            EditorGUILayout.LabelField(items.Length == 0 ? "없음" : string.Join(", ", items.Select(preview.ClinicItemName)), EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("응답과 전달 기록", EditorStyles.boldLabel);
            foreach (string reply in visit.replies) EditorGUILayout.LabelField(reply, EditorStyles.wordWrappedLabel);
            foreach (string flag in visits[selected].dialogue.SelectMany(l => l.responseRoutes).Select(r => r.remember)
                .Where(id => !string.IsNullOrWhiteSpace(id) && preview.GetTrigger(id)).Distinct())
                EditorGUILayout.LabelField("선택 기록 · " + flag, EditorStyles.wordWrappedLabel);
        }
    }
}
