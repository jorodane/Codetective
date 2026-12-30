using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    [Serializable] public sealed class FieldPassage
    {
        public string otherId = "";
        public int meters = 60;
        [NonSerialized] public int side; // 0 north, 1 east, 2 south, 3 west.
        public FieldPassage Copy() => (FieldPassage)MemberwiseClone();
    }

    [Serializable] public sealed class FieldLayout
    {
        public bool enabled;
        public int column, row, entryMeters;
        public FieldPassage[] passages = Array.Empty<FieldPassage>();
        public FieldSoundCue[] sounds = Array.Empty<FieldSoundCue>();
        public bool playOnce;
    }

    // Coordinates are percentages within a room. The room and carrier are mutually exclusive.
    [Serializable] public sealed class FieldPlacement
    {
        public string objectId = "", placeId = "", carrier = "";
        public int x = 50, y = 50;
        public string form = "";
        public bool fixedObject, handToThread;
        public string appearTrigger = "";
        public int patrolMinutes, alternateX, alternateY;
        public string changeTrigger = "", changedForm = "";
        public FieldPlacement Copy() => (FieldPlacement)MemberwiseClone();
    }

    [Serializable] public sealed class FieldContact
    {
        public string id, label, form;
        public int x, y;
        public bool person, portable;
        public FieldContact Copy() => (FieldContact)MemberwiseClone();
    }

    [Serializable] public sealed class FieldObservation
    {
        public string placeId;
        public int day;
        public double minute;
        public FieldContact[] contacts = Array.Empty<FieldContact>();
        public FieldObservation Copy() => new FieldObservation { placeId = placeId, day = day, minute = minute,
            contacts = contacts.Select(c => c.Copy()).ToArray() };
    }

    public sealed class FieldRoomView
    {
        public string Id, Label, Sector;
        public int Column, Row;
        public bool Live, HasSoundHistory;
        public FieldObservation Last;
        // Undisclosed destinations have neither an ID nor a distance.
        public FieldPassage[] Exits;
        public string[] Occupants;
    }

    public sealed partial class KernelRuntime
    {
        private sealed class MapRoom
        {
            public string Id, Sector;
            public int Column, Row, Entry;
            public FieldSoundCue[] Sounds;
            public bool PlayOnce;
            public double Cycle;
            public readonly List<FieldPassage> Exits = new List<FieldPassage>();
        }
        private readonly Dictionary<string, MapRoom> fieldRooms = new Dictionary<string, MapRoom>(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldPlacement> placements = new Dictionary<string, FieldPlacement>(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldPlacement> initialPlacements = new Dictionary<string, FieldPlacement>(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldObservation> fieldMemory = new Dictionary<string, FieldObservation>(StringComparer.Ordinal);
        public bool IsMapped(string id) => !string.IsNullOrEmpty(id) && fieldRooms.ContainsKey(id);
        private bool FieldKnown(string id) => IsDiscovered(id) && !IsIdentityOnly(id) && IsPlayerVisible(Entity(id));
        private bool OnSite(ThreadAgent a, string room) => a.State != AgentState.Disconnected && !a.Travelling && !a.IsTransferring && a.PlaceId == room;
        public string FieldName(string id) => KnownName(id, "미확인");

        public void RegisterFieldRoom(string id, string sector, FieldLayout layout)
        {
            if (Entity(id)?.Kind != DataKind.Place || string.IsNullOrEmpty(sector) || layout == null ||
                layout.column < 0 || layout.column > 2 || layout.row < 0 || layout.row > 2 || layout.entryMeters < 0 ||
                IsMapped(id) || fieldRooms.Values.Any(r => r.Sector == sector && r.Column == layout.column && r.Row == layout.row))
                throw new CommandException("지도 위치가 유효하지 않거나 다른 장소와 겹칩니다. " + id);
            var sounds = PrepareFieldSounds(id, layout.sounds);
            fieldRooms.Add(id, new MapRoom { Id = id, Sector = sector, Column = layout.column, Row = layout.row, Entry = layout.entryMeters,
                Sounds = sounds, PlayOnce = layout.playOnce, Cycle = sounds.Sum(s => s.segment.seconds) });
            Revision++;
        }

        public void ConnectFieldRooms(string from, string to, int meters)
        {
            if (!IsMapped(from) || !IsMapped(to) || from == to || meters <= 0 || fieldRooms[from].Sector != fieldRooms[to].Sector ||
                fieldRooms[from].Exits.Any(e => e.otherId == to))
                throw new CommandException("통로의 두 장소와 거리를 확인하세요. " + from + " / " + to);
            int dx = fieldRooms[to].Column - fieldRooms[from].Column, dy = fieldRooms[to].Row - fieldRooms[from].Row;
            int side = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? 1 : 3) : (dy > 0 ? 2 : 0);
            fieldRooms[from].Exits.Add(new FieldPassage { otherId = to, meters = meters, side = side });
            fieldRooms[to].Exits.Add(new FieldPassage { otherId = from, meters = meters, side = (side + 2) % 4 });
            Revision++;
        }

        public void ValidateFieldMap()
        {
            foreach (var room in fieldRooms.Values)
                foreach (var cue in room.Sounds)
                    if (!string.IsNullOrEmpty(cue.sourceId) && !placements.ContainsKey(cue.sourceId))
                        throw new CommandException("현장음의 발생 대상을 지도에 배치하세요. " + room.Id + " / " + cue.sourceId);
            var reached = new HashSet<string>(fieldRooms.Values.Where(r => r.Entry > 0).Select(r => r.Id));
            var queue = new Queue<string>(reached);
            while (queue.Count > 0)
                foreach (var exit in fieldRooms[queue.Dequeue()].Exits)
                    if (reached.Add(exit.otherId)) queue.Enqueue(exit.otherId);
            foreach (string id in fieldRooms.Keys)
                if (!reached.Contains(id)) throw new CommandException("외부 진입점에서 이어지는 통로가 없습니다. " + id);
        }

        public void RegisterFieldObject(string id, FieldPlacement position)
        {
            DataKind? kind = Entity(id)?.Kind;
            if (kind != DataKind.Item && kind != DataKind.Person || position == null || placements.ContainsKey(id) ||
                !IsMapped(position.placeId) || !string.IsNullOrEmpty(position.carrier) || !ValidPoint(position.x, position.y) ||
                position.patrolMinutes < 0 || position.patrolMinutes > 0 && (kind != DataKind.Person || !ValidPoint(position.alternateX, position.alternateY)))
                throw new CommandException("현장 배치를 확인하세요. " + id);
            var placement = position.Copy();
            placement.objectId = id;
            initialPlacements.Add(id, placement.Copy());
            placements.Add(id, placement);
            Revision++;
        }

        private static bool ValidPoint(int x, int y) => x >= 0 && x <= 100 && y >= 0 && y <= 100;

        // World actions and schedules can move an object without notifying a remote observer.
        public void SetFieldPosition(string objectId, string placeId, int x, int y, string form = null)
        {
            if (string.IsNullOrEmpty(objectId) || !placements.TryGetValue(objectId, out var value) || !IsMapped(placeId) || !ValidPoint(x, y) ||
                !string.IsNullOrEmpty(value.carrier))
                throw new CommandException("유효하지 않은 현장 위치입니다.");
            value.placeId = placeId; value.x = x; value.y = y;
            if (form != null) value.form = form;
            value.patrolMinutes = 0;
            Revision++;
            RefreshFieldSight();
            NarrativeUpdated();
        }

        private bool Present(FieldPlacement p) => string.IsNullOrEmpty(p.appearTrigger) || GetTrigger(p.appearTrigger);

        private static (int x, int y) PositionAt(FieldPlacement p, double minute) =>
            p.patrolMinutes > 0 && ((int)(minute + MinuteEpsilon) / p.patrolMinutes) % 2 != 0 ?
                (p.alternateX, p.alternateY) : (p.x, p.y);

        private FieldContact Contact(FieldPlacement p)
        {
            var position = PositionAt(p, Minute);
            bool person = Entity(p.objectId).Kind == DataKind.Person;
            return new FieldContact { id = p.objectId, label = FieldName(p.objectId),
                form = !string.IsNullOrEmpty(p.changeTrigger) && GetTrigger(p.changeTrigger) ? p.changedForm : p.form,
                x = position.x, y = position.y,
                person = person, portable = !person && !p.fixedObject };
        }

        // Called by the simulation, even when the monitor is closed. Only occupied rooms
        // replace their last observation. Nothing here discloses a new case object.
        private int lastFieldRevision = -1;
        private int lastFieldMinute = -1;
        private void RefreshFieldSight()
        {
            if (fieldRooms.Count == 0 || !string.IsNullOrEmpty(executingAgent)) return;
            int now = Day * 1440 + (int)Minute;
            if (lastFieldRevision == Revision && lastFieldMinute == now)
            {
                foreach (ThreadAgent a in Threads)
                    if (OnSite(a, a.PlaceId) && fieldMemory.TryGetValue(a.PlaceId, out var current)) current.minute = Minute;
                return;
            }
            lastFieldRevision = Revision; lastFieldMinute = now;
            foreach (string room in Threads.Where(a => IsMapped(a.PlaceId) && OnSite(a, a.PlaceId)).Select(a => a.PlaceId).Distinct())
            {
                if (!FieldKnown(room)) continue;
                fieldMemory[room] = new FieldObservation { placeId = room, day = Day, minute = Minute,
                    contacts = placements.Values.Where(p => p.placeId == room && Present(p) && FieldKnown(p.objectId)).Select(Contact).ToArray() };
            }
        }

        public FieldRoomView[] FieldMap()
        {
            RefreshFieldSight();
            return fieldRooms.Values.Where(r => FieldKnown(r.Id)).Select(room =>
            {
                string[] here = Threads.Where(a => OnSite(a, room.Id)).Select(a => a.Id).ToArray();
                FieldObservation last = fieldMemory.TryGetValue(room.Id, out var observation) ? observation.Copy() : null;
                if (last != null) last.contacts = last.contacts.Where(p => FieldKnown(p.id)).ToArray();
                return new FieldRoomView { Id = room.Id, Sector = room.Sector, Label = FieldName(room.Id),
                    Column = room.Column, Row = room.Row, Live = here.Length > 0, HasSoundHistory = fieldSounds.ContainsKey(room.Id), Last = last, Occupants = here,
                    Exits = room.Exits.Select(e => FieldKnown(e.otherId) ? e.Copy() : new FieldPassage { meters = 0, side = e.side }).ToArray() };
            }).ToArray();
        }

        public string[] ThreadInventory(string id) => Agent(id) == null ? Array.Empty<string>() :
            placements.Values.Where(p => p.carrier == id && FieldKnown(p.objectId)).Select(p => p.objectId).ToArray();

        public string FieldLocation(string id)
        {
            if (string.IsNullOrEmpty(id) || !FieldKnown(id)) return "";
            if (Agent(id) is ThreadAgent thread) return ThreadPosition(thread);
            RefreshFieldSight();
            if (placements.TryGetValue(id, out var placed) && !string.IsNullOrEmpty(placed.carrier))
                return AtClinic(placed.carrier) ? "" : "소지  " + placed.carrier;
            var sighting = LastSighting(id);
            if (sighting == null) return "";
            return FieldName(sighting.placeId) + "  ·  " + (Threads.Any(a => OnSite(a, sighting.placeId)) ?
                "실시간" : "DAY " + sighting.day + " " + TimeOfDay(sighting.minute));
        }

        private FieldObservation LastSighting(string id) => fieldMemory.Values.Where(o => FieldKnown(o.placeId) &&
            o.contacts.Any(c => c.id == id)).OrderByDescending(o => o.day).ThenByDescending(o => o.minute)
            .ThenByDescending(o => Threads.Any(a => OnSite(a, o.placeId))).FirstOrDefault();

        private void RestoreFieldMap(KernelSnapshot save)
        {
            placements.Clear(); fieldMemory.Clear(); lastFieldRevision = -1;
            foreach (var p in initialPlacements) placements.Add(p.Key, p.Value.Copy());
            foreach (var p in save.fieldObjects ?? Array.Empty<FieldPlacement>())
            {
                if (p == null || string.IsNullOrEmpty(p.objectId) || Entity(p.objectId) == null) continue;
                if (!ValidPoint(p.x, p.y) || (string.IsNullOrEmpty(p.carrier) ? !IsMapped(p.placeId) :
                    (Agent(p.carrier) == null && !AtClinic(p.carrier)) || p.fixedObject || !string.IsNullOrEmpty(p.placeId) || Entity(p.objectId)?.Kind != DataKind.Item))
                    throw new CommandException("저장된 현장 물건의 위치를 확인하세요.");
                placements[p.objectId] = p.Copy();
            }
            foreach (var o in save.fieldMemory ?? Array.Empty<FieldObservation>())
            {
                if (o == null || !IsMapped(o.placeId)) continue;
                if (o.day < 1 || o.day > Day || !ValidRecordMinute(o.minute) || o.contacts == null ||
                    o.contacts.Any(c => c == null || string.IsNullOrEmpty(c.id) || !ValidPoint(c.x, c.y)))
                    throw new CommandException("저장된 현장 관측 기록을 확인하세요.");
                fieldMemory[o.placeId] = o.Copy();
            }
            foreach (var agent in Threads)
            {
                if (agent.Travelling && (!IsMapped(agent.DestinationId) || agent.Delay < 0 || double.IsNaN(agent.Delay) ||
                    double.IsInfinity(agent.Delay) || agent.State != AgentState.Executing && agent.State != AgentState.Waiting))
                    throw new CommandException("저장된 이동 경로가 유효하지 않습니다.");
                if (!IsMapped(agent.PlaceId)) agent.PlaceId = "";
            }
            ValidateTransfers();
            RefreshFieldSight();
        }
    }
}
