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
        private Dictionary<string, string> consultationItems;
        private static readonly int[] BookingStarts = Enumerable.Range(9, 9).Select(h => h * 60)
            .Where(ClinicHours.IsBookableHour).ToArray();

        private void AddAppointment(Vector2 at)
        {
            var roots = document.nodes.Where(n => n.kind == CaseNodeKind.Conversation).ToArray();
            int start = IsWalkInPlan ? ClinicHours.Opening : BookingStarts.FirstOrDefault(time => !roots.Any(n =>
                n.visitRules.startMinute <= time && time < (n.visitRules.endMinute > 0 ?
                    n.visitRules.endMinute : n.visitRules.startMinute + ClinicHours.MinutesPerSlot)));
            if (start == 0) throw new CommandException("예약 가능한 시간이 없습니다.");
            string prefix = IsWalkInPlan ? "visit_" : "booking_";
            int suffix = 1;
            while (roots.Any(n => n.consultationKey == prefix + suffix)) suffix++;
            at = FreePosition(at, CaseNodeKind.Conversation, "");
            CaseNode added = null;
            Change("Add clinic visit", () => added = CodeCaseConsultationGraph.AddAppointment(document, prefix + suffix, start, at.x, at.y));
            SelectNode(added);
        }

        private void DrawBooking(SerializedProperty field, CaseNode node)
        {
            var rules = field.FindPropertyRelative("visitRules");
            bool existing = consultationAsset is not ClinicDayPlanAsset plan || plan.plan.appointments.Any(a => a.id == node.consultationKey);
            if (existing) EditorGUILayout.LabelField(IsWalkInPlan ? "방문 ID" : "예약 ID", node.consultationKey);
            else Property(field, "consultationKey", "새 상담 ID");
            var profileId = rules.FindPropertyRelative("profileId");
            var name = rules.FindPropertyRelative("patientName");
            var title = rules.FindPropertyRelative("title");
            EditorGUI.BeginChangeCheck();
            var profiles = consultationScenario?.profiles;
            if (profiles != null)
            {
                var people = (profiles.characters ?? Array.Empty<CharacterProfileAsset>()).Where(p => p != null && !string.IsNullOrEmpty(p.Id)).ToArray();
                int selected = Array.FindIndex(people, p => p.Id == profileId.stringValue) + 1;
                int next = EditorGUILayout.Popup("인물 프로필", selected, new[] { "직접 지정 · 기본 모델" }
                    .Concat(people.Select(p => p.name + " · " + p.Id)).ToArray());
                if (next > 0 && next != selected)
                {
                    var person = people[next - 1];
                    profileId.stringValue = person.Id;
                    if (!string.IsNullOrWhiteSpace(person.entity?.displayName)) name.stringValue = person.entity.displayName;
                }
                if (next == 0 && selected > 0) profileId.stringValue = "";
            }
            Property(rules, "profileId", "인물 ID");
            Property(rules, "patientName", "손님 이름");
            Property(rules, "title", "상담 제목");
            if (EditorGUI.EndChangeCheck()) field.FindPropertyRelative("title").stringValue = name.stringValue + " · " + title.stringValue;
            Property(rules, "description", "예약 내용");
            DrawGuestWishes(rules);
            if (consultationAsset is ClinicDayPlanAsset && !IsWalkInPlan)
            {
                var start = rules.FindPropertyRelative("startMinute");
                var end = rules.FindPropertyRelative("endMinute");
                int before = start.intValue;
                int duration = end.intValue > before ? (end.intValue - before) / 60 : 1;
                int time = EditorGUILayout.IntPopup("시작", before, BookingStarts.Select(h => KernelRuntime.TimeOfDay(h)).ToArray(), BookingStarts);
                int maxHours = ((time < ClinicHours.LunchStart ? ClinicHours.LunchStart : ClinicHours.Closing) - time) / 60;
                int hours = EditorGUILayout.IntSlider("상담 시간", Math.Min(duration, maxHours), 1, Math.Max(1, maxHours));
                if (before != time || hours != duration)
                {
                    start.intValue = time;
                    end.intValue = time + 60 * hours;
                }
            }
            if (IsWalkInPlan) EditorGUILayout.HelpBox("방문 조건을 충족하면 예약 사이 빈 시간에 한 번 찾아옵니다.", MessageType.None);
        }

        private void DrawGuestWishes(SerializedProperty rules)
        {
            Property(rules, "coffeeReply", "커피를 받으면");
            Property(rules, "secondCupReply", "두 번째 커피");
            Property(rules, "declineReply", "사양할 때");
            Property(rules, "repeatDeclineReply", "다시 사양할 때");
            var wishes = rules.FindPropertyRelative("wishes");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("필요한 비품  " + wishes.arraySize + "개", EditorStyles.boldLabel);
                if (GUILayout.Button("+", GUILayout.Width(27)))
                {
                    int index = wishes.arraySize++;
                    var added = wishes.GetArrayElementAtIndex(index);
                    added.FindPropertyRelative("itemId").stringValue = "";
                    added.FindPropertyRelative("reply").stringValue = "";
                }
            }
            if (wishes.arraySize == 0) return;
            var supplies = ConsultationSupplies();
            for (int i = 0; i < wishes.arraySize; i++)
            {
                var row = wishes.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("−", GUILayout.Width(24)))
                    {
                        wishes.DeleteArrayElementAtIndex(i--);
                        continue;
                    }
                    DrawItemPicker(row.FindPropertyRelative("itemId"), supplies, "상담 비품 선택",
                        "프로필 목록에 상담 비품을 추가하세요.");
                }
                Property(row, "reply", "받았을 때");
            }
        }

        private Dictionary<string, string> ConsultationItems()
        {
            if (consultationItems != null) return consultationItems;
            var items = new Dictionary<string, string>(StringComparer.Ordinal);
            var cases = consultationScenario != null ? consultationScenario.ReadCaseDocuments() : OtherCaseDocuments();
            foreach (var source in cases)
            {
                var texts = new ContentTextCatalog();
                texts.Install(source.translations);
                foreach (var item in source.objects.Where(o => o != null && !o.shared &&
                    BranchPlan.Schemas.Find(o.schema)?.IsA(BranchPlan.Schemas.Require("Item")) == true && o.placement?.fixedObject != true))
                    items[item.id] = source.title + " / " + texts.Resolve(item.labelKey, item.label, "ko");
            }
            if (PreviewWorld != null)
            {
                var world = PreviewWorld.CreateRuntime();
                foreach (var item in world.Entities.Values.Where(e => e.Kind == DataKind.Item && e.Schema.IsA(world.Schemas.Require("Item"))))
                    if (!items.ContainsKey(item.Id)) items.Add(item.Id, "세계 / " + item.Label);
            }
            return consultationItems = items;
        }

        private Dictionary<string, string> ExchangeItems(ConsultationExchange exchange)
        {
            if (exchange != ConsultationExchange.Keepsake) return ConsultationItems();
            return PropLabels(consultationScenario?.profiles?.keepsakes);
        }

        private Dictionary<string, string> ConsultationSupplies() => PropLabels(consultationScenario?.profiles?.supplies);

        private static Dictionary<string, string> PropLabels(ClinicProp[] props)
        {
            var gifts = props ?? Array.Empty<ClinicProp>();
            var items = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var gift in gifts)
                if (gift != null && !string.IsNullOrWhiteSpace(gift.id))
                    items[gift.id] = $"CASE {gift.caseNumber:00} / {gift.title}";
            return items;
        }

        private void ValidateExchangeItems()
        {
            var supplies = ConsultationSupplies();
            foreach (var root in document.nodes.Where(n => n.kind == CaseNodeKind.Conversation))
            {
                GuestWish.Validate(root.visitRules?.wishes);
                foreach (var wish in root.visitRules?.wishes ?? Array.Empty<GuestWish>())
                    if (!supplies.ContainsKey(wish.itemId))
                        throw new CommandException("프로필 목록의 상담 비품을 선택하세요. " + root.title);
            }
            foreach (var line in document.nodes.Where(n => n.kind == CaseNodeKind.Dialogue))
                foreach (var route in line.consultationLine.responseRoutes ?? Array.Empty<ConsultationResponseRoute>())
                    if (route != null && route.exchange != ConsultationExchange.None &&
                        (string.IsNullOrEmpty(route.itemId) || !ExchangeItems(route.exchange).ContainsKey(route.itemId)))
                        throw new CommandException((route.exchange == ConsultationExchange.Keepsake ?
                            "프로필 목록의 상담 기념품을 선택하세요. " : "전달할 수 있는 물건이나 도구를 선택하세요. ") + line.id);
        }

        private static void AppendChoiceOutcome(SerializedProperty outcomes)
        {
            // Unity copies the last array element on growth. A new button must
            // never inherit an existing hand-off or relationship flag.
            int index = outcomes.arraySize++;
            var route = outcomes.GetArrayElementAtIndex(index);
            route.FindPropertyRelative("exchange").intValue = 0;
            route.FindPropertyRelative("itemId").stringValue = "";
            route.FindPropertyRelative("remember").stringValue = "";
            route.FindPropertyRelative("endConsultation").boolValue = false;
            route.FindPropertyRelative("nextLineId").stringValue = "";
        }

        private void DrawItemPicker(SerializedProperty id, Dictionary<string, string> items, string prompt, string empty)
        {
            items.TryGetValue(id.stringValue ?? "", out string caption);
            if (!GUILayout.Button(caption ?? prompt, WrappedButton)) return;
            string path = id.propertyPath;
            var menu = new GenericMenu();
            foreach (var item in items.OrderBy(p => p.Value))
                menu.AddItem(new GUIContent(item.Value.Replace(" / ", "/") + "  (" + item.Key + ")"),
                    item.Key == id.stringValue, () => SetSerializedText(path, item.Key));
            if (items.Count == 0) menu.AddDisabledItem(new GUIContent(empty));
            menu.ShowAsContext();
        }

        private void DrawChoiceOutcome(SerializedProperty route)
        {
            var kind = route.FindPropertyRelative("exchange");
            var id = route.FindPropertyRelative("itemId");
            bool wasGift = kind.intValue == (int)ConsultationExchange.Keepsake;
            kind.intValue = EditorGUILayout.Popup("물건 전달", kind.intValue, new[] { "없음", "손님에게 받기", "손님에게 건네기", "기념품 받기" });
            bool gift = kind.intValue == (int)ConsultationExchange.Keepsake;
            if (gift != wasGift) id.stringValue = "";
            if (kind.intValue != 0)
            {
                var items = ExchangeItems((ConsultationExchange)kind.intValue);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PrefixLabel(gift ? "기념품" : "물건");
                    DrawItemPicker(id, items, gift ? "상담 기념품 선택" : "물건이나 도구 선택",
                        gift ? "프로필 목록에 상담 기념품을 추가하세요." : "케이스에 이동 가능한 물건을 추가하세요.");
                }
                if (gift && items.ContainsKey(id.stringValue ?? ""))
                    EditorGUILayout.LabelField("받은 기록 · " + KernelRuntime.KeepsakeTrigger(id.stringValue), EditorStyles.wordWrappedLabel);
            }
            else if (!string.IsNullOrEmpty(id.stringValue)) id.stringValue = "";
            EditorGUILayout.PropertyField(route.FindPropertyRelative("remember"),
                new GUIContent("선택 기록", "선택 성공 시 켤 조건 ID. 다음 방문이나 수사 조건에서 사용합니다."));
        }
    }
}
