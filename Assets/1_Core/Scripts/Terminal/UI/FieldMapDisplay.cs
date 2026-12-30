using Codetective.Presentation;
using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    // Draw and hit-test in the same top-left coordinates, before the CRT surface is bent.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class FieldMapDisplay : MaskableGraphic, IPointerMoveHandler, IPointerEnterHandler, IPointerExitHandler,
        IPointerClickHandler, IBeginDragHandler, IDragHandler, IScrollHandler
    {
        internal enum Symbol { Room, Person, Item, Thread, Entrance }
        internal struct Target
        {
            internal Rect Bounds, NameBounds;
            internal Symbol Kind;
            internal string Id, Label, Detail;
            internal bool Live;
        }

        private static readonly Vector2[] Axes = { Vector2.left, Vector2.right, Vector2.up, Vector2.down };
        internal static readonly Color Signal = new Color(0.36f, 1, 0.59f);
        internal static readonly Color Memory = new Color(0.39f, 0.68f, 0.61f);
        private static readonly Color Amber = new Color(1, 0.79f, 0.35f);
        private static readonly Color Grid = new Color(0.054f, 0.15f, 0.105f);
        private static readonly Color Cursor = new Color(0.91f, 1, 0.58f);
        private readonly List<Target> targets = new List<Target>();
        private readonly List<Text> labels = new List<Text>();
        private readonly List<(Vector2 a, Vector2 b)> passages = new List<(Vector2, Vector2)>();
        private FieldRoomView[] rooms = Array.Empty<FieldRoomView>();
        private Font font;
        private CrtScreen screen;
        private int used, highlight = -1;
        private Vector2 pan, pointer, lastDrag;
        private bool over, blink;
        private string focused;
        private FieldSoundOrigin trace;
        internal float Zoom { get; private set; } = 1;
        internal Target? Hover => highlight < 0 ? (Target?)null : targets[highlight];
        internal Action<Target> Click;
        internal Func<string, string> ThreadLabel;
        private bool roomsOnly;
        internal bool RoomsOnly
        {
            get => roomsOnly;
            set
            {
                roomsOnly = value;
                highlight = over ? Hit(pointer) : -1;
                SetVerticesDirty();
            }
        }
        private Vector2 Center => rectTransform.rect.size * 0.5f;

        internal void Bind(Font typeface)
        {
            font = typeface;
            screen = GetComponentInParent<CrtScreen>(true);
        }

        // Compare only the player's current observation snapshots. Hidden
        // contacts and doors must never influence a reveal.
        private readonly HashSet<string> acquired = new HashSet<string>();
        private float reveal = 1;
        internal void Show(FieldRoomView[] sites, bool dim)
        {
            if (PresentationMotion.Enabled)
            {
                bool added = false;
                foreach (var site in sites)
                    if (site.Live && !rooms.Any(old => old.Live && old.Id == site.Id))
                    {
                        if (!added) acquired.Clear();
                        acquired.Add(site.Id);
                        added = true;
                    }
                if (added) MotionCue.Play(this, .42f, t =>
                {
                    if (this == null) return;
                    reveal = t;
                    SetVerticesDirty();
                });
            }
            rooms = sites;
            blink = dim;
            Layout();
        }

        internal void SetBlink(bool dim)
        {
            if (dim == blink) return;
            blink = dim;
            SetVerticesDirty();
        }

        internal void ResetView(string focus = null)
        {
            focused = focus;
            Zoom = 1;
            pan = Vector2.zero;
            over = false;
            Layout();
        }

        internal void Scale(float factor) => ZoomAt(Center, factor);

        private void ZoomAt(Vector2 anchor, float factor)
        {
            float next = Mathf.Clamp(Zoom * factor, 0.64f, 2.5f);
            pan = anchor - Center + (pan + Center - anchor) * (next / Zoom);
            Zoom = next;
            ClampPan();
            Layout();
        }

        private void ClampPan()
        {
            Vector2 limit = Center * Mathf.Max(0, Zoom - 1);
            pan = Vector2.Max(-limit, Vector2.Min(limit, pan));
        }

        private static Rect Around(Vector2 center, float width, float height) =>
            new Rect(center.x - width / 2, center.y - height / 2, width, height);

        private void Caption(string value, Rect box, int size, Color tint)
        {
            if (used == labels.Count)
            {
                var added = MonitorWidgets.Label(transform, font, Vector2.zero, Vector2.zero, "");
                added.alignment = TextAnchor.MiddleCenter;
                added.resizeTextForBestFit = true;
                added.resizeTextMinSize = 12;
                labels.Add(added);
            }
            Text t = labels[used++];
            t.rectTransform.anchoredPosition = new Vector2(box.x, -box.y);
            t.rectTransform.sizeDelta = box.size;
            t.resizeTextMaxSize = t.fontSize = size;
            t.color = tint;
            t.text = value;
            t.enabled = true;
        }

        private void Layout()
        {
            targets.Clear(); passages.Clear();
            used = 0;
            if (rooms.Length == 0)
                Caption("아직 확인된 현장이 없습니다.", Around(Center, 540, 60), 25, Memory);
            else
            {
                int left = rooms.Min(r => r.Column), top = rooms.Min(r => r.Row);
                Vector2 pitch = new Vector2((rectTransform.rect.width - 12) / (rooms.Max(r => r.Column) - left + 1),
                    (rectTransform.rect.height - 12) / (rooms.Max(r => r.Row) - top + 1));
                Vector2 origin = Center + pan - (Center - new Vector2(6, 6)) * Zoom;
                Rect Box(FieldRoomView r) => Around(origin + Vector2.Scale(pitch, new Vector2(r.Column - left + 0.5f,
                    r.Row - top + 0.5f)) * Zoom, (pitch.x - 52) * Zoom, (pitch.y - 38) * Zoom);
                foreach (var room in rooms) AddRoom(room, Box(room));
                foreach (var room in rooms)
                {
                    Rect box = Box(room);
                    foreach (var group in room.Exits.Where(e => string.IsNullOrEmpty(e.otherId)).GroupBy(e => e.side))
                    {
                        int count = group.Count();
                        for (int i = 0; i < count; i++) AddEntrance(box, group.Key, i, count);
                    }
                    foreach (var exit in room.Exits)
                    {
                        if (!string.IsNullOrEmpty(exit.otherId) && string.CompareOrdinal(room.Id, exit.otherId) < 0)
                        {
                            var other = rooms.FirstOrDefault(r => r.Id == exit.otherId);
                            if (other == null) continue;
                            Rect end = Box(other);
                            Vector2 delta = end.center - box.center;
                            float fraction = Mathf.Max(Mathf.Abs(delta.x) / box.width, Mathf.Abs(delta.y) / box.height);
                            Vector2 offset = delta * (0.5f / fraction);
                            passages.Add((box.center + offset, end.center - offset));
                            if (Zoom >= 0.95f)
                                Caption(exit.meters + "m", Around((box.center + end.center) * 0.5f +
                                    (delta.x == 0 ? new Vector2(27, 0) : new Vector2(0, -13)), 48, 20), 16, Memory);
                        }
                    }
                    AddMarkers(room, box);
                }
            }
            for (int i = used; i < labels.Count; i++) labels[i].enabled = false;
            highlight = over ? Hit(pointer) : -1;
            SetVerticesDirty();
        }

        private static string Stamp(FieldRoomView room) => room.Live ? "LIVE" : room.Last == null ? "미답사" :
            "D" + room.Last.day.ToString("00") + "  " + KernelRuntime.TimeOfDay(room.Last.minute);

        private void AddRoom(FieldRoomView room, Rect box)
        {
            Color tint = room.Live ? Signal : Memory;
            targets.Add(new Target { Bounds = box, Kind = Symbol.Room, Id = room.Id, Label = room.Label,
                Detail = Stamp(room), Live = room.Live });
            Caption(room.Label, Around(box.center, box.width - 14, Mathf.Min(box.height - 16, 92)),
                Mathf.Clamp(Mathf.FloorToInt((box.width - 14) / Mathf.Max(4, room.Label.Length)), 15, 60), new Color(tint.r, tint.g, tint.b, room.Live ? 0.42f : 0.53f));
            if (room.Live && box.width < 53 + 35 * room.Occupants.Length) return;
            float width = Mathf.Min(box.width - 12, room.Live ? 44 : 91);
            Caption(Stamp(room), new Rect(box.x + 5, box.y + 3, width, 20), 16, tint);
        }

        private void AddEntrance(Rect room, int side, int index, int count)
        {
            Vector2 direction = side == 0 ? Vector2.down : side == 1 ? Vector2.right : side == 2 ? Vector2.up : Vector2.left;
            Vector2 center = room.center + Vector2.Scale(direction, room.size * 0.5f) + direction * 5;
            float spacing = Mathf.Min(32, (direction.x == 0 ? room.width : room.height) / count);
            center += Vector2.Perpendicular(direction) * (spacing * (index - (count - 1) / 2f));
            targets.Add(new Target { Bounds = Around(center, direction.x == 0 ? 24 : 13, direction.x == 0 ? 13 : 24),
                Kind = Symbol.Entrance, Label = "통로", Detail = "목적지 미확인" });
        }

        private static Vector2 PointInRoom(Rect box, int x, int y, bool person) => new Vector2(
            Mathf.Lerp(box.xMin + 18, box.xMax - 18, x / 100f),
            Mathf.Lerp(box.yMin + 26, box.yMax - (person ? 34 : 19), y / 100f));

        private bool SoundPoint(out Vector2 point)
        {
            point = default;
            if (trace == null) return false;
            foreach (var t in targets)
                if (t.Kind == Symbol.Room && t.Id == trace.RoomId)
                {
                    point = PointInRoom(t.Bounds, trace.X, trace.Y, trace.Person);
                    return true;
                }
            return false;
        }

        internal void TraceSound(FieldSoundOrigin origin, bool reveal = false)
        {
            if (!reveal && trace?.RoomId == origin?.RoomId && trace?.X == origin?.X &&
                trace?.Y == origin?.Y && trace?.Person == origin?.Person && trace?.Time == origin?.Time) return;
            trace = origin;
            // Hover never moves the viewport. Pinning can bring an off-screen point into view.
            if (reveal && SoundPoint(out Vector2 point))
            {
                Vector2 edge = Vector2.one * 34;
                Vector2 visible = Vector2.Max(edge, Vector2.Min(rectTransform.rect.size - edge, point));
                if (visible != point)
                {
                    pan += visible - point;
                    ClampPan();
                    Layout();
                }
            }
            SetVerticesDirty();
        }

        private void AddMarkers(FieldRoomView room, Rect box)
        {
            if (room.Last != null)
            {
                foreach (FieldContact p in room.Last.contacts)
                {
                    Vector2 at = PointInRoom(box, p.x, p.y, p.person);
                    string form = string.IsNullOrEmpty(p.form) ? "" : p.form + "  /  ";
                    if (!p.person) form += p.portable ? "휴대 가능  /  " : "고정  /  ";
                    var marker = new Target { Bounds = Around(at, 26, 26), Kind = p.person ? Symbol.Person : Symbol.Item,
                        Id = p.id, Label = p.label, Detail = form + room.Label + "  /  " + Stamp(room), Live = room.Live };
                    if (p.person && Zoom >= 0.95f)
                    {
                        float width = Mathf.Min(box.width - 6, Mathf.Min(164, 6 + 18 * p.label.Length));
                        // Only offset the caption if the name would fall outside this room.
                        float center = Mathf.Clamp(at.x, box.xMin + width * 0.5f, box.xMax - width * 0.5f);
                        marker.NameBounds = Around(new Vector2(center, at.y + 19), width, 23);
                        Caption(p.label, marker.NameBounds, 18, room.Live ? MonitorWidgets.Foreground : Memory);
                    }
                    targets.Add(marker);
                }
            }
            for (int i = 0; i < room.Occupants.Length; i++)
            {
                string id = room.Occupants[i];
                var rect = new Rect(box.xMax - 37 - i * 35, box.yMin + 3, 32, 22);
                targets.Add(new Target { Bounds = rect, Kind = Symbol.Thread, Id = id, Label = ThreadLabel(id),
                    Detail = room.Label + "  /  LIVE", Live = true });
                Caption("T" + id.Substring(Mathf.Max(0, id.Length - 2)), rect, 15, Signal);
            }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect area = new Rect(Vector2.zero, rectTransform.rect.size);
            Fill(mesh, area, new Color(0.009f, 0.042f, 0.032f));
            for (float x = 18; x < area.width; x += 36) Fill(mesh, new Rect(x, 0, 1, area.height), Grid);
            for (float y = 16; y < area.height; y += 36) Fill(mesh, new Rect(0, y, area.width, 1), Grid);
            foreach (var path in passages) Line(mesh, path.a, path.b, Memory);
            foreach (var t in targets)
            {
                Rect r = t.Bounds;
                if (!r.Overlaps(area)) continue;
                Color ink = t.Live ? Signal : Memory;
                switch (t.Kind)
                {
                    case Symbol.Room:
                        Fill(mesh, r, t.Live ? new Color(0.025f, 0.135f, 0.08f) : new Color(0.027f, 0.073f, 0.061f));
                        Frame(mesh, r, t.Live ? 3 : 1.5f, ink);
                        if (reveal < 1 && t.Live && acquired.Contains(t.Id))
                        {
                            Color ping = Signal;
                            ping.a = .72f * (1 - reveal) * PresentationMotion.Strength;
                            float inset = 4 + 10 * PresentationMotion.Ease(reveal);
                            if (r.width > inset * 2 && r.height > inset * 2)
                                Frame(mesh, new Rect(r.x + inset, r.y + inset, r.width - inset * 2, r.height - inset * 2), 2, ping);
                        }
                        break;
                    case Symbol.Person:
                        if (t.Live && blink) ink.a = 0.17f;
                        Fill(mesh, Around(r.center, 12, 6), ink);
                        Fill(mesh, Around(r.center, 10, 10), ink);
                        Fill(mesh, Around(r.center, 6, 12), ink);
                        break;
                    case Symbol.Item:
                        Frame(mesh, Around(r.center, 13, 13), 3, t.Live ? Amber : Memory);
                        break;
                    case Symbol.Thread:
                        Frame(mesh, r, 1, Signal);
                        break;
                    case Symbol.Entrance:
                        Fill(mesh, r, Grid);
                        Frame(mesh, r, 2, Amber);
                        break;
                }
                if (t.Kind == Symbol.Room && t.Id == focused) Frame(mesh, r, 3, Cursor);
            }
            if (Hover is Target selected)
            {
                var b = selected.Bounds;
                Frame(mesh, Around(b.center, b.width + 6, b.height + 6), 2.5f, Cursor);
            }
            if (SoundPoint(out Vector2 point))
            {
                // A separate sight, never a current contact or a clickable identity.
                Vector2 inset = Vector2.one * 16;
                Vector2 at = Vector2.Max(inset, Vector2.Min(area.size - inset, point));
                if (at == point)
                {
                    Frame(mesh, Around(point, 36, 36), 2, Amber);
                    Frame(mesh, Around(point, 7, 7), 2, Amber);
                    foreach (var axis in Axes) Line(mesh, point + axis * 11, point + axis * 27, Amber);
                }
                else
                {
                    var dir = (point - at).normalized;
                    var perpendicular = Vector2.Perpendicular(dir);
                    Line(mesh, at + dir * 8, at - dir * 5 + perpendicular * 9, Amber);
                    Line(mesh, at + dir * 8, at - dir * 5 - perpendicular * 9, Amber);
                }
            }
            Frame(mesh, area, 2, Memory);
        }

        private static void Frame(VertexHelper mesh, Rect r, float weight, Color tint)
        {
            Fill(mesh, new Rect(r.x, r.y, r.width, weight), tint);
            Fill(mesh, new Rect(r.x, r.yMax - weight, r.width, weight), tint);
            Fill(mesh, new Rect(r.x, r.y, weight, r.height), tint);
            Fill(mesh, new Rect(r.xMax - weight, r.y, weight, r.height), tint);
        }

        private static void Line(VertexHelper mesh, Vector2 start, Vector2 end, Color tint)
        {
            Vector2 n = Vector2.Perpendicular(end - start).normalized * 1.6f;
            Quad(mesh, start - n, start + n, end + n, end - n, tint);
        }

        private static void Fill(VertexHelper mesh, Rect r, Color tint) =>
            Quad(mesh, r.min, new Vector2(r.xMin, r.yMax), r.max, new Vector2(r.xMax, r.yMin), tint);

        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color tint)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(new Vector3(a.x, -a.y), tint, Vector2.zero);
            mesh.AddVert(new Vector3(b.x, -b.y), tint, Vector2.zero);
            mesh.AddVert(new Vector3(c.x, -c.y), tint, Vector2.zero);
            mesh.AddVert(new Vector3(d.x, -d.y), tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i + 2, i + 3, i);
        }

        private bool Point(PointerEventData data, out Vector2 point, bool outside = false)
        {
            point = default;
            using (new CrtPointerProjection(data, screen))
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position,
                    data.pressEventCamera ?? data.enterEventCamera, out var local)) return false;
                point = new Vector2(local.x, -local.y);
                return outside || rectTransform.rect.Contains(local);
            }
        }

        private int Hit(Vector2 point)
        {
            int room = -1, caption = -1;
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                var t = targets[i];
                if (RoomsOnly && t.Kind != Symbol.Room && t.Kind != Symbol.Entrance) continue;
                if (t.Kind == Symbol.Person && t.NameBounds.Contains(point)) caption = i;
                if (!t.Bounds.Contains(point)) continue;
                if (t.Kind != Symbol.Room) return i;
                room = i;
            }
            return caption >= 0 ? caption : room;
        }

        public void OnPointerEnter(PointerEventData data) => OnPointerMove(data);
        public void OnPointerMove(PointerEventData data)
        {
            over = !data.dragging && Point(data, out pointer);
            int next = over ? Hit(pointer) : -1;
            if (highlight == next) return;
            highlight = next;
            SetVerticesDirty();
        }

        public void OnPointerExit(PointerEventData data) => ClearHover();

        internal void ClearHover()
        {
            highlight = -1; over = false;
            SetVerticesDirty();
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || data.dragging || !Point(data, out var p)) return;
            int i = Hit(p);
            if (i >= 0 && !string.IsNullOrEmpty(targets[i].Id)) Click?.Invoke(targets[i]);
        }

        public void OnScroll(PointerEventData data)
        {
            if (data.scrollDelta.y != 0 && Point(data, out var p)) ZoomAt(p, data.scrollDelta.y > 0 ? 1.25f : 0.8f);
        }

        public void OnBeginDrag(PointerEventData data)
        {
            data.eligibleForClick = false;
            Point(data, out lastDrag, true);
        }

        public void OnDrag(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || !Point(data, out var p, true)) return;
            over = false;
            pan += p - lastDrag;
            lastDrag = p;
            ClampPan();
            Layout();
        }
    }
}
