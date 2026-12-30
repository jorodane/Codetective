using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public sealed partial class KernelRuntime
    {
        // The save keeps the same placement and storage keys for existing desk/drawer positions.
        // Only the scene and authoring previews enumerate these physical items.
        private const string Headquarters = "@hq";
        private const string GuestPrefix = "@guest:";
        public const string ParcelDelivery = "deliverItem", ParcelPickup = "collectItem";
        public static string ParcelStorageId(string id) => "desk.parcel." + id;
        public int ParcelRevision { get; private set; }
        // Local props never acquire a field placement or a terminal identity. Supplies
        // start in the room and leave it once. A keepsake travels the other way.
        private readonly Dictionary<string, (string title, bool supply)> clinicProps =
            new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
        private const string KeepsakePrefix = "clinic.keepsake.", GivenPrefix = "clinic.given.";
        public static string KeepsakeTrigger(string id) => KeepsakePrefix + id;
        public static string SupplyGivenTrigger(string id) => GivenPrefix + id;

        public void RegisterKeepsake(string id, string title) => RegisterClinicProp(id, title, false);
        public void RegisterClinicSupply(string id, string title) => RegisterClinicProp(id, title, true);
        private void RegisterClinicProp(string id, string title, bool supply)
        {
            if (!CommandParser.IsIdentifier(id) || string.IsNullOrWhiteSpace(title) || clinicProps.ContainsKey(id) || Entity(id) != null)
                throw new CommandException("상담 소품의 ID와 이름을 확인하세요. " + id);
            clinicProps.Add(id, (title, supply));
        }
        public bool HasKeepsake(string id) => id != null && clinicProps.TryGetValue(id, out var prop) &&
            !prop.supply && GetTrigger(KeepsakeTrigger(id));
        public bool IsClinicSupply(string id) => id != null && clinicProps.TryGetValue(id, out var prop) && prop.supply;
        public bool SupplyAvailable(string id) => IsClinicSupply(id) && !GetTrigger(SupplyGivenTrigger(id));
        public string[] ClinicItemIds() => placements.Values.Where(p => p.carrier == Headquarters)
            .Select(p => p.objectId).Concat(clinicProps.Keys.Where(id => SupplyAvailable(id) || HasKeepsake(id))).ToArray();
        private static bool AtClinic(string carrier) => carrier == Headquarters ||
            carrier != null && carrier.StartsWith(GuestPrefix, StringComparison.Ordinal) && carrier.Length > GuestPrefix.Length;
        internal bool DeliveryBusy => Threads.Any(t => !string.IsNullOrEmpty(t.SceneAction));
        internal IEnumerable<string> RequestableItems() => placements.Values.Where(p => !p.fixedObject &&
            !string.IsNullOrEmpty(p.carrier) && Agent(p.carrier)?.State == AgentState.Ready && FieldKnown(p.objectId))
            .Select(p => p.objectId);

        public string ClinicItemName(string id) => clinicProps.TryGetValue(id, out var prop) ? prop.title :
            Entity(id) is Entity item ? Text(item.LabelKey, item.Label) : id;

        private bool Reserved(string id) => Threads.Any(t => t.TransferItemId == id);

        public Datum RequestItem(string id)
        {
            RequireConsole();
            if (!string.IsNullOrEmpty(executingAgent)) throw new CommandException("물건 전달은 지휘소에서 직접 지시하세요.");
            if (string.IsNullOrEmpty(id) || !placements.TryGetValue(id, out var item) || item.fixedObject ||
                Entity(id)?.Kind != DataKind.Item || !FieldKnown(id) || string.IsNullOrEmpty(item.carrier) || Agent(item.carrier) == null)
                throw new CommandException("Thread가 소지 중인 물건을 선택하세요.");
            return OrderParcel(id, Agent(item.carrier), true);
        }

        // Called by the held object's action, never by a terminal operation.
        public void HandItemToThread(string id, string thread)
        {
            if (!IsInClinic(id)) throw new CommandException("상담소에서 건넬 물건을 집어 주세요.");
            OrderParcel(id, Agent(thread), false);
        }

        public string ThreadHandoffDenial(ThreadAgent agent)
        {
            if (DeliveryBusy) return "진행 중인 전달을 먼저 마쳐 주세요.";
            if (agent == null || agent.State != AgentState.Ready) return "대기 중인 Thread를 선택하세요.";
            return RouteMinutes(agent.PlaceId, "") < 0 ? "지휘소로 돌아올 수 있는 경로가 없습니다." : null;
        }

        private Datum OrderParcel(string id, ThreadAgent agent, bool inbound)
        {
            string denial = ThreadHandoffDenial(agent);
            if (denial != null) throw new CommandException(denial);
            double travel = RouteMinutes(agent.PlaceId, "");
            RefreshFieldSight();
            agent.TransferItemId = id;
            agent.SceneAction = inbound ? ParcelDelivery : ParcelPickup;
            agent.State = AgentState.Executing;
            agent.Delay = travel + 0.5;
            if (!inbound)
            {
                // A physical pickup takes the item out of its drawer immediately.
                SetItemStorage(ParcelStorageId(id), null);
                ParcelRevision++;
            }
            agent.Message = inbound ? FieldName(id) + " / 상담소로 운반 중" : "상담소로 인수하러 이동 중";
            Revision++;
            NarrativeUpdated();
            string message = agent.Id + " / " + agent.Message + " / " + agent.Delay.ToString("0.0") + "분";
            if (DryRun) ReachHeadquarters(agent);
            return Datum.Ref(DataKind.Task, agent.Id, message);
        }

        private void ReachHeadquarters(ThreadAgent agent)
        {
            agent.PlaceId = "";
            agent.Location = "지휘소";
            agent.Delay = -1;
            agent.State = AgentState.Waiting;
            agent.Message = "보안 전달 중";
            Revision++;
            NarrativeUpdated();
            if (DryRun || SceneActionRequested == null) CompleteParcel(agent.Id, agent.TransferItemId);
            else SceneActionRequested.Invoke(agent.Id, agent.SceneAction);
        }

        public void CompleteParcel(string agentId, string itemId)
        {
            var agent = Agent(agentId);
            if (agent?.State != AgentState.Waiting || string.IsNullOrEmpty(itemId) || agent.TransferItemId != itemId) return;
            bool inbound = agent.SceneAction == ParcelDelivery;
            var item = placements[itemId];
            if (item.carrier != (inbound ? agent.Id : Headquarters)) throw new CommandException("물건의 인계 위치를 확인하세요.");
            agent.SceneAction = null;
            agent.TransferItemId = null;
            agent.State = AgentState.Ready;
            if (!inbound) Discover(itemId, agent.Id + " · 상담소에서 인수");
            string name = FieldName(itemId);
            string outcome = inbound ? " / 책상에 전달 완료" : " / 인수 완료";
            agent.Message = name + outcome;
            agent.Report = inbound ? Datum.Text(agent.Message) : Reference(Entity(itemId));
            ChangeCustody(item, inbound ? Headquarters : agent.Id);
            if (dayLedger != null) dayLedger.completedThreadTasks++;
            string caption = !inbound && ObjectReferenceText.IsReferenceLabel(name) ? "[[" + itemId + "|" + name + "]]" : name;
            string message = agent.Id + " › " + caption + outcome;
            if (!QueueFieldReport(message)) RecordFieldReport(message);
            Report(agent.Id + " › " + agent.Message);
            CheckCaseOutcomes();
        }

        private void ChangeCustody(FieldPlacement item, string carrier)
        {
            item.carrier = carrier;
            item.placeId = "";
            if (carrier != Headquarters) SetItemStorage(ParcelStorageId(item.objectId), null);
            ParcelRevision++;
            Revision++;
            NarrativeUpdated();
        }

        public bool IsCarriedByThread(string id) => !string.IsNullOrEmpty(id) &&
            placements.TryGetValue(id, out var item) && !string.IsNullOrEmpty(item.carrier) &&
            Agent(item.carrier) is ThreadAgent agent && agent.State != AgentState.Disconnected && !Reserved(id);
        public bool IsInClinic(string id) => !string.IsNullOrEmpty(id) &&
            placements.TryGetValue(id, out var item) && item.carrier == Headquarters && !Reserved(id);

        // Scenario entry point for a previously unplaced item. Existing physical
        // objects must travel from their present owner instead.
        public bool CanReceiveNewItem(string id) => !string.IsNullOrEmpty(id) && !placements.ContainsKey(id) &&
            Entity(id)?.Kind == DataKind.Item && Entity(id).Schema.IsA(Schemas.Require("Item"));

        public void ReceiveNewItem(string id)
        {
            if (!CanReceiveNewItem(id)) throw new CommandException("새로 수령할 수 없는 물건입니다.");
            var item = new FieldPlacement { objectId = id };
            placements.Add(id, item);
            ChangeCustody(item, Headquarters);
        }

        // Routes are rechecked on click. A parcel may have left, or just arrived,
        // since the UI last measured this choice.
        public string ConsultationChoiceDenial(int index, string heldItemId = null)
        {
            var line = CurrentConsultation;
            if (line == null || index < 0 || index >= line.ResponseCount) return "현재 상담의 응답을 선택하세요.";
            var route = ConsultationFlow.Route(line, index);
            if (route == null || route.exchange == ConsultationExchange.None) return null;
            if (route.exchange == ConsultationExchange.Keepsake)
            {
                if (ActiveVisit == null || route.itemId == null || !clinicProps.TryGetValue(route.itemId, out var prop) || prop.supply) return "기념품을 확인할 수 없음";
                return HasKeepsake(route.itemId) ? "이미 받은 기념품" : null;
            }
            if (Entity(route.itemId)?.Kind != DataKind.Item || ActiveVisit == null) return "물건을 확인할 수 없음";
            placements.TryGetValue(route.itemId, out var item);
            if (route.exchange == ConsultationExchange.FromGuest)
                return CanReceiveNewItem(route.itemId) || item?.carrier == GuestPrefix + ActiveVisit.profileId ? null : "손님이 소지하지 않음";
            if (Reserved(route.itemId)) return "전달 중";
            if (IsInClinic(route.itemId)) return heldItemId == route.itemId ? null : "직접 집어서 건네기";
            return item != null && !string.IsNullOrEmpty(item.carrier) && Agent(item.carrier) != null ?
                ObjectName(item.carrier) + " 소지 · 지휘소에서 물건요청" : "물건이 필요함";
        }

        public string ConsultationChoiceCaption(int index, string heldItemId = null)
        {
            var line = CurrentConsultation;
            var route = ConsultationFlow.Route(line, index);
            string caption = line.responses[index];
            if (route == null || route.exchange == ConsultationExchange.None || route.exchange == ConsultationExchange.Keepsake)
                return caption;
            string denial = ConsultationChoiceDenial(index, heldItemId);
            string name = route.exchange == ConsultationExchange.FromGuest || IsInClinic(route.itemId) ?
                ClinicItemName(route.itemId) : FieldName(route.itemId);
            return caption + "  [" + name + " · " + (denial ?? (route.exchange == ConsultationExchange.FromGuest ? "받기" : "건네기")) + "]";
        }

        private void ApplyConsultationChoice(AppointmentProgress visit, ConsultationLine line, int index)
        {
            var route = ConsultationFlow.Route(line, index);
            string record = TimeOfDay(Minute) + "  " + ObjectReferenceText.PlainText(line.responses[index]);
            if (route?.exchange == ConsultationExchange.Keepsake)
            {
                SetTrigger(KeepsakeTrigger(route.itemId), true);
                record += "  [" + ClinicItemName(route.itemId) + "]";
            }
            else if (route != null && route.exchange != ConsultationExchange.None)
            {
                bool incoming = route.exchange == ConsultationExchange.FromGuest;
                if (incoming && !placements.ContainsKey(route.itemId)) ReceiveNewItem(route.itemId);
                else ChangeCustody(placements[route.itemId], incoming ? Headquarters : GuestPrefix + visit.profileId);
                string receipt = ClinicItemName(route.itemId) + (incoming ? " 수령" : " 전달");
                record += "  [" + receipt + "]";
                Report(visit.patientName + " / " + receipt);
            }
            visit.replies = (visit.replies ?? Array.Empty<string>()).Append(record).ToArray();
            if (!string.IsNullOrWhiteSpace(route?.remember)) SetTrigger(route.remember, true);
            if (route?.ChangesStory == true) CheckCaseOutcomes();
        }

        // Validate after case installation. Scheduled appointments and reservation
        // mail can be registered before their case's objects exist.
        public void ValidateConsultationItems()
        {
            foreach (var visit in appointmentDefinitions.Values)
            {
                foreach (var wish in visit.wishes)
                    if (!IsClinicSupply(wish.itemId))
                        throw new CommandException("등록되지 않은 상담 비품입니다. " + visit.id + " / " + wish.itemId);
                foreach (var line in visit.dialogue)
                    foreach (var route in line.responseRoutes ?? Array.Empty<ConsultationResponseRoute>())
                    {
                        if (route == null || route.exchange == ConsultationExchange.None) continue;
                        if (route.exchange == ConsultationExchange.Keepsake)
                        {
                            if (!clinicProps.TryGetValue(route.itemId, out var prop) || prop.supply) throw new CommandException("등록되지 않은 상담 기념품입니다. " + route.itemId);
                            continue;
                        }
                        Entity item = Entity(route.itemId);
                        if (item?.Kind != DataKind.Item || !item.Schema.IsA(Schemas.Require("Item")) ||
                            initialPlacements.TryGetValue(item.Id, out var placement) && placement.fixedObject)
                            throw new CommandException("상담에서 주고받을 물건을 확인하세요. " + visit.id + " / " + route.itemId);
                    }
            }
        }

        private void ValidateTransfers()
        {
            if (Threads.Count(t => !string.IsNullOrEmpty(t.SceneAction)) > 1)
                throw new CommandException("저장된 보안 전달이 중복됩니다.");
            foreach (var agent in Threads)
            {
                bool inbound = agent.SceneAction == ParcelDelivery;
                if (!inbound && agent.SceneAction != ParcelPickup && string.IsNullOrEmpty(agent.TransferItemId)) continue;
                if (!inbound && agent.SceneAction != ParcelPickup || string.IsNullOrEmpty(agent.TransferItemId) ||
                    !placements.TryGetValue(agent.TransferItemId, out var item) || item.fixedObject ||
                    item.carrier != (inbound ? agent.Id : Headquarters) || agent.Travelling || agent.Frames.Count != 0 ||
                    (agent.State == AgentState.Executing ? agent.Delay < 0 || double.IsNaN(agent.Delay) || double.IsInfinity(agent.Delay) :
                    agent.State != AgentState.Waiting || agent.PlaceId != ""))
                    throw new CommandException("저장된 물건 전달 정보를 확인하세요.");
            }
            ParcelRevision++;
        }
    }
}
