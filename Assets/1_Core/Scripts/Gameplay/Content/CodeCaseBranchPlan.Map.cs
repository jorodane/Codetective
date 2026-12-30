using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public sealed partial class CodeCaseBranchPlan
    {
        public IEnumerable<CaseObject> MapRooms => document.objects.Where(o => o != null && !o.shared &&
            o.map?.enabled == true && Schema(o.id)?.Kind == DataKind.Place);

        public CaseObject RoomAt(int cell) => MapRooms.FirstOrDefault(o => o.map.column == cell % 3 && o.map.row == cell / 3);

        // The editor stores just one link per undirected passage, including passages added in the inspector.
        public IEnumerable<(CaseObject From, CaseObject To, FieldPassage Exit)> MapPassages()
        {
            var rooms = MapRooms.ToArray();
            foreach (var room in rooms)
                foreach (var exit in room.map.passages ?? Array.Empty<FieldPassage>())
                {
                    var to = rooms.FirstOrDefault(o => o.id == exit?.otherId);
                    if (to != null) yield return (room, to, exit);
                }
        }

        public HashSet<string> AccessibleRooms()
        {
            var seen = new HashSet<string>(MapRooms.Where(o => o.map.entryMeters > 0).Select(o => o.id));
            var links = MapPassages().Where(p => p.Exit.meters > 0).ToArray();
            var queue = new Queue<string>(seen);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                foreach (var link in links)
                {
                    string other = id == link.From.id ? link.To.id : id == link.To.id ? link.From.id : null;
                    if (other != null && seen.Add(other)) queue.Enqueue(other);
                }
            }
            return seen;
        }

        public void ConnectRooms(CaseObject from, CaseObject to, int meters)
        {
            if (from == to || !MapRooms.Contains(from) || !MapRooms.Contains(to) || meters <= 0)
                throw new CommandException("서로 다른 두 방과 1m 이상의 거리를 선택하세요.");
            if (MapPassages().Any(p => p.From == from && p.To == to || p.From == to && p.To == from))
                throw new CommandException("이미 양방향 통로가 있습니다.");
            from.map.passages = (from.map.passages ?? Array.Empty<FieldPassage>())
                .Append(new FieldPassage { otherId = to.id, meters = meters }).ToArray();
        }

        public bool CanPlace(CaseObject item, int cell, bool alternate = false)
        {
            if (item == null || item.shared || !document.objects.Contains(item) || cell < 0 || cell > 8) return false;
            var kind = Schema(item.id)?.Kind;
            var room = RoomAt(cell);
            if (kind == DataKind.Place) return !alternate && (room == null || room == item);
            if (room == null || kind != DataKind.Person && kind != DataKind.Item) return false;
            return !alternate || kind == DataKind.Person && item.placement?.patrolMinutes > 0 && item.placement.placeId == room.id;
        }

        public void PlaceOnMap(CaseObject item, int cell, int x = 50, int y = 50, bool alternate = false)
        {
            if (!CanPlace(item, cell, alternate) || x < 0 || y < 0 || x > 100 || y > 100)
                throw new CommandException("장소는 빈 칸에, 인물과 물건은 방 안에 배치하세요.");
            if (Schema(item.id).Kind == DataKind.Place)
            {
                // Give a new map a reachable entrance. Moving a room preserves its settings and all references.
                bool first = !MapRooms.Any();
                item.map ??= new FieldLayout();
                if (first && !item.map.enabled && item.map.entryMeters == 0) item.map.entryMeters = 60;
                item.map.enabled = true;
                item.map.column = cell % 3;
                item.map.row = cell / 3;
                return;
            }
            var point = item.placement ??= new FieldPlacement();
            if (alternate) { point.alternateX = x; point.alternateY = y; }
            else { point.placeId = RoomAt(cell).id; point.x = x; point.y = y; }
        }
    }
}
