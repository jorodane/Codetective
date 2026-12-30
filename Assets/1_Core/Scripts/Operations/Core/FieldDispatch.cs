using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public sealed partial class KernelRuntime
    {
        public const int WalkingMetersPerMinute = 60;
        public string ThreadPosition(ThreadAgent agent)
        {
            if (agent.State == AgentState.Disconnected) return "통신 두절";
            if (agent.IsTransferring) return agent.Message;
            if (agent.Travelling) return (FieldKnown(agent.DestinationId) ? FieldName(agent.DestinationId) : "현장") + " 이동 중";
            if (IsMapped(agent.PlaceId)) return FieldKnown(agent.PlaceId) ? FieldName(agent.PlaceId) : "위치 미확인";
            return agent.Location;
        }

        public string ThreadStatus(ThreadAgent agent)
        {
            var items = ThreadInventory(agent.Id);
            string time = agent.MinutesLeft > 0 ? " / " + agent.MinutesLeft.ToString("0.0") + "분 남음" : "";
            return agent.State + " / " + agent.Message + "\n" + ThreadPosition(agent) + time + "\n소지품  " +
                (items.Length == 0 ? "없음" : string.Join(", ", items.Select(FieldName)));
        }

        // The empty vertex represents deployment from outside. Interior rooms can be
        // reached only via known passages. Each edge is bidirectional.
        public double TravelMinutes(string threadId, string destination)
        {
            var agent = Agent(threadId);
            if (agent == null || agent.State == AgentState.Disconnected || agent.Travelling || !IsMapped(destination) || !FieldKnown(destination)) return -1;
            return RouteMinutes(agent.PlaceId, destination);
        }

        private double RouteMinutes(string start, string destination)
        {
            if (start == destination) return 0;
            var distances = new Dictionary<string, double> { [start] = 0 };
            var visited = new HashSet<string>();
            while (distances.Count > 0)
            {
                var next = distances.OrderBy(p => p.Value).First();
                if (next.Key == destination) return next.Value / WalkingMetersPerMinute;
                visited.Add(next.Key);
                distances.Remove(next.Key);
                void Offer(string id, int meters)
                {
                    if (meters <= 0 || visited.Contains(id) || id.Length != 0 && !FieldKnown(id)) return;
                    double distance = next.Value + meters;
                    if (!distances.TryGetValue(id, out double before) || distance < before) distances[id] = distance;
                }
                if (next.Key.Length == 0)
                {
                    foreach (MapRoom room in fieldRooms.Values) Offer(room.Id, room.Entry);
                }
                else
                {
                    var room = fieldRooms[next.Key];
                    Offer("", room.Entry);
                    foreach (FieldPassage passage in room.Exits) Offer(passage.otherId, passage.meters);
                }
            }
            return -1;
        }

        private void Depart(ThreadAgent agent, string destination, double minutes)
        {
            RefreshFieldSight();
            agent.DestinationId = destination;
            agent.Delay = minutes;
            agent.State = AgentState.Executing;
            agent.Message = FieldName(destination) + " 이동 중";
            Revision++;
        }

        public Datum MoveThread(string id, string destination)
        {
            RequireConsole();
            ThreadAgent agent = Agent(id);
            if (agent != null && executingAgent == id && IsMapped(destination) && agent.PlaceId == destination && !agent.Travelling)
                return Datum.Text(FieldName(destination) + " 도착");
            if (agent == null || agent.State != AgentState.Ready) throw new CommandException("대기 중인 Thread를 선택하세요.");
            if (!IsMapped(destination))
            {
                if (fieldRooms.Count != 0) throw new CommandException("현장 지도에 등록된 장소를 선택하세요.");
                return DispatchAction(id, Entity(destination), "enter");
            }
            double time = TravelMinutes(id, destination);
            if (time < 0) throw new CommandException("확인된 이동 경로가 없습니다.");
            if (time == 0) return Datum.Text("이미 현장에 있습니다.");
            Depart(agent, destination, time);
            NarrativeUpdated();
            return Datum.Ref(DataKind.Task, id, id + " / " + agent.Message + " / " + time.ToString("0.0") + "분");
        }

        private void Arrive(ThreadAgent agent)
        {
            agent.PlaceId = agent.DestinationId;
            agent.DestinationId = "";
            agent.Location = FieldName(agent.PlaceId);
            agent.Delay = -1;
            if (agent.Frames.Count == 0)
            {
                agent.State = AgentState.Ready;
                agent.Message = agent.Location + " 도착";
                QueueFieldReport(agent.Id + " › " + agent.Message);
                Report(agent.Id + " / " + agent.Message);
            }
            Revision++;
            RefreshFieldSight();
            NarrativeUpdated();
        }

        private static bool Handling(Entity target, Operation action) => target.Kind == DataKind.Thread &&
            (action.Code == "pickUp" || action.Code == "drop");

        private bool Physical(Entity target, Operation action, Datum[] args)
        {
            if (Handling(target, action)) return true;
            if (action.DispatchToThread && (IsMapped(target.Id) || target.Kind == DataKind.Item && placements.ContainsKey(target.Id))) return true;
            switch (action.Code)
            {
                case "combine": case "open": case "use": case "disassemble": case "detain":
                    return PhysicalIds(target, args).Any(id => IsMapped(id) || placements.ContainsKey(id));
                default: return false;
            }
        }

        private static IEnumerable<string> PhysicalIds(Entity target, Datum[] arguments)
        {
            if (target.Kind == DataKind.Place || target.Kind == DataKind.Item || target.Kind == DataKind.Person) yield return target.Id;
            foreach (var id in PhysicalIds(arguments)) yield return id;
        }

        private static IEnumerable<string> PhysicalIds(Datum[] arguments)
        {
            foreach (Datum d in arguments)
            {
                if (d.kind == DataKind.Array || d.kind == DataKind.Dictionary)
                {
                    foreach (string id in PhysicalIds(d.Elements)) yield return id;
                }
                else if (d.kind == DataKind.Item || d.kind == DataKind.Place || d.kind == DataKind.Person) yield return d.id;
            }
        }

        // Planning uses the last report. A moved item is not a free remote tracking device.
        private (string room, string holder) WorkSite(Entity target, Operation action, Datum[] args)
        {
            if (!Physical(target, action, args)) return ("", "");
            string room = "", holder = Handling(target, action) ? target.Id : "";
            if (Handling(target, action) && (!placements.TryGetValue(args[0].id, out var item) || item.fixedObject ||
                (action.Code == "drop" ? item.carrier != target.Id : !string.IsNullOrEmpty(item.carrier))))
                throw new CommandException("현장에서 직접 옮길 수 있는 물건과 소지한 Thread를 확인하세요.");
            foreach (string id in PhysicalIds(target, args))
            {
                string place = id;
                if (placements.TryGetValue(id, out var p))
                {
                    if (!string.IsNullOrEmpty(p.carrier))
                    {
                        if (AtClinic(p.carrier)) throw new CommandException(p.carrier == Headquarters ?
                            "상담소에서 물건을 직접 집어 Thread에게 건네세요." : "상담 손님이 소지한 물건입니다.");
                        if (holder != "" && holder != p.carrier) throw new CommandException("한 Thread가 두 물건을 다룰 수 있도록 내려놓거나 옮기세요.");
                        holder = p.carrier;
                        continue;
                    }
                    place = LastSighting(id)?.placeId;
                    if (string.IsNullOrEmpty(place)) throw new CommandException("위치를 확인할 수 없습니다. Thread를 현장에 보내세요.");
                }
                if (!IsMapped(place)) throw new CommandException("위치를 확인할 수 없는 대상입니다.");
                if (room != "" && room != place) throw new CommandException("두 대상의 위치가 다릅니다. 물건을 같은 장소로 옮기세요.");
                room = place;
            }
            return (room, holder);
        }

        private (ThreadAgent agent, string destination, double time) SelectFieldAgent(string requested, Entity target, Operation action, Datum[] args)
        {
            RefreshFieldSight();
            var site = WorkSite(target, action, args);
            if (site.room.Length == 0 && site.holder != "" && Agent(site.holder) is ThreadAgent holder && !IsMapped(holder.PlaceId))
                throw new CommandException("Thread를 현장으로 이동시킨 뒤 물건을 조작하세요.");
            ThreadAgent chosen = null;
            double best = double.MaxValue;
            foreach (ThreadAgent agent in Threads)
            {
                if (agent.State != AgentState.Ready || requested != null && agent.Id != requested ||
                    site.holder != "" && site.holder != agent.Id) continue;
                double time = site.room.Length == 0 ? 0 : TravelMinutes(agent.Id, site.room);
                if (time < 0 || time >= best) continue;
                best = time; chosen = agent;
            }
            if (chosen == null) throw new CommandException("이 작업에 배정할 수 있는 Thread가 없습니다. 경로와 소지품을 확인하세요.");
            return (chosen, site.room, best);
        }

        private void CheckReach(ThreadAgent agent, Entity target, Operation action, Datum[] args)
        {
            if (!Physical(target, action, args)) return;
            if (agent == null || agent.Travelling || !IsMapped(agent.PlaceId) || Handling(target, action) && target.Id != agent.Id)
                throw new CommandException("담당 Thread가 현장에 도착해야 합니다.");
            foreach (string id in PhysicalIds(target, args))
            {
                bool reachable = placements.TryGetValue(id, out var p) ? p.carrier == agent.Id || p.placeId == agent.PlaceId && Present(p) : agent.PlaceId == id;
                if (!reachable || !FieldKnown(id)) throw new CommandException("현장에서 대상에 접근할 수 없습니다. 위치와 소지품을 다시 확인하세요.");
            }
        }

        internal bool HasFieldItems(string id, bool take) => Agent(id) != null && placements.Values.Any(p =>
            !p.fixedObject && Entity(p.objectId)?.Kind == DataKind.Item && FieldKnown(p.objectId) &&
            (take ? string.IsNullOrEmpty(p.carrier) && LastSighting(p.objectId) != null :
                p.carrier == id && IsMapped(Agent(id).PlaceId) && !Agent(id).IsTransferring));

        internal Datum HandleFieldItem(Invocation call, bool take)
        {
            var agent = Agent(call.AgentId);
            if (agent == null || !placements.TryGetValue(call.Arguments[0].id, out var item) || item.fixedObject ||
                (take ? item.placeId != agent.PlaceId : item.carrier != agent.Id))
                throw new CommandException("해당 물건을 옮길 수 없습니다.");
            item.carrier = take ? agent.Id : "";
            item.placeId = take ? "" : agent.PlaceId;
            if (!take)
            {
                // Spread dropped items out, so each marker remains selectable.
                var other = placements.Values.Where(p => p != item && p.placeId == item.placeId && Present(p)).ToArray();
                var spot = (from y in new[] { 84, 50, 16 } from x in new[] { 50, 25, 75, 0, 100 }
                    orderby other.Select(p => Math.Abs(p.x - x) + Math.Abs(p.y - y)).DefaultIfEmpty(0).Min() descending
                    select (x, y)).First();
                item.x = spot.x; item.y = spot.y;
            }
            Revision++;
            return Datum.Text(FieldName(item.objectId) + (take ? " 소지" : " 내려놓음"));
        }

        private void ReceiveTool(ThreadAgent agent, Datum result)
        {
            if (agent == null || result.kind != DataKind.Item || !IsMapped(agent.PlaceId)) return;
            if (!placements.TryGetValue(result.id, out var item))
            {
                item = new FieldPlacement { objectId = result.id };
                placements.Add(result.id, item);
            }
            else if (item.fixedObject || !string.IsNullOrEmpty(item.carrier) && item.carrier != agent.Id ||
                !string.IsNullOrEmpty(item.placeId) && item.placeId != agent.PlaceId) return;
            item.carrier = agent.Id;
            item.placeId = "";
            Revision++;
        }
    }
}
