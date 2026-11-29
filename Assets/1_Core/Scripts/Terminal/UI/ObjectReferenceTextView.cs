using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Draws command and reference highlights around the actual glyphs of a uGUI label.</summary>
    [RequireComponent(typeof(Text)), DisallowMultipleComponent]
    public sealed class ObjectReferenceTextView : MonoBehaviour, ICanvasRaycastFilter, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private static readonly Color32 LinkColor = new Color(1f, 0.80f, 0.44f);
        private static readonly Color32 DialogueColor = new Color(0.62f, 0.96f, 0.76f);
        private static readonly Color32 ExampleColor = new Color(0.86f, 1f, 0.91f);
        private static readonly Color LinkBackground = new Color(0.42f, 0.29f, 0.09f, 0.68f);
        private static readonly Color HoverBackground = new Color(0.61f, 0.43f, 0.15f, 0.9f);
        private static readonly Color ExampleBackground = new Color(0.13f, 0.28f, 0.20f, 0.92f);
        private readonly List<(Rect glyphs, Rect block, int link)> links = new List<(Rect, Rect, int)>();
        private readonly List<Rect> dialogue = new List<Rect>();
        private readonly List<Rect> examples = new List<Rect>();
        private ObjectReferenceSpan[] spans = Array.Empty<ObjectReferenceSpan>();
        private IReadOnlyList<(int Start, int Length)> dialogueRanges = Array.Empty<(int, int)>();
        private IReadOnlyList<(int Start, int Length)> exampleRanges = Array.Empty<(int, int)>();
        private Action<string, string> clicked;
        private Text label;
        private CrtScreen screen;
        private TextBlockBackground background;
        private PointerEventData hoverPointer;
        private int hoveredLink = -1;
        private bool layoutValid;
        private Vector2 measuredSize;

        public static ObjectReferenceTextView Attach(Text label, Action<string, string> onClick = null)
        {
            var view = label.GetComponent<ObjectReferenceTextView>() ?? label.gameObject.AddComponent<ObjectReferenceTextView>();
            if (view.label == null)
            {
                view.label = label;
                view.screen = label.GetComponentInParent<CrtScreen>();
                label.supportRichText = false;
                var mesh = label.GetComponent<CrtMeshEffect>() ?? label.gameObject.AddComponent<CrtMeshEffect>();
                mesh.BeforeBend += view.Decorate;
                label.RegisterDirtyVerticesCallback(view.InvalidateLayout);
            }
            view.clicked = onClick;
            if (onClick != null) label.raycastTarget = view.spans.Length > 0;
            return view;
        }

        public void Show(ObjectReferenceText content, Func<string, bool> visible)
        {
            ShowTranscript(PadBlocks(new TerminalTranscript(content), visible), visible);
        }

        internal void ShowTranscript(TerminalTranscript content, Func<string, bool> visible)
        {
            label.text = content.Text;
            if (!dialogueRanges.SequenceEqual(content.Dialogue) || !exampleRanges.SequenceEqual(content.CommandExamples))
            {
                dialogueRanges = content.Dialogue;
                exampleRanges = content.CommandExamples;
                UpdateStyling();
            }
            SetSpans(content.Content.Spans.Where(span => visible(span.Id)));
        }

        internal void SetSpans(IEnumerable<ObjectReferenceSpan> spans)
        {
            var next = spans.ToArray();
            if (this.spans.SequenceEqual(next)) return;
            this.spans = next;
            if (clicked != null) label.raycastTarget = next.Length > 0;
            SetHoveredLink(-1);
            UpdateStyling();
        }

        // Reserve side padding during wrapping in read-only text. The editable input uses
        // the same block colors without adding characters to the draft or moving its caret.
        internal static TerminalTranscript PadBlocks(TerminalTranscript content, Func<string, bool> visible)
        {
            if (content.CommandExamples.Count == 0 && content.Content.Spans.Count == 0) return content;
            var ranges = content.CommandExamples
                .Concat(content.Content.Spans.Where(span => visible(span.Id)).Select(span => (span.Start, span.Length)))
                .OrderBy(range => range.Start).ToArray();
            if (ranges.Length == 0) return content;

            var parts = new List<TerminalTranscript>();
            var space = new TerminalTranscript("\u00A0");
            int previous = 0;
            for (int i = 0; i < ranges.Length; i++)
            {
                int start = ranges[i].Start;
                int end = start + ranges[i].Length;
                // Keep a reference intact if it overlaps an example.
                while (i + 1 < ranges.Length && ranges[i + 1].Start < end)
                {
                    i++;
                    end = Math.Max(end, ranges[i].Start + ranges[i].Length);
                }
                if (previous < start) parts.Add(content.Slice(previous, start - previous));
                parts.Add(space);
                parts.Add(content.Slice(start, end - start));
                parts.Add(space);
                previous = end;
            }
            if (previous < content.Text.Length) parts.Add(content.Slice(previous, content.Text.Length - previous));
            return TerminalTranscript.Join("", parts);
        }

        private void UpdateStyling()
        {
            bool hasBlocks = spans.Length > 0 || exampleRanges.Count > 0;
            if (hasBlocks && background == null) background = TextBlockBackground.Attach(label, this);
            if (background != null) background.gameObject.SetActive(hasBlocks);
            InvalidateLayout();
            label.SetVerticesDirty();
        }

        private void InvalidateLayout()
        {
            layoutValid = false;
            if (background != null) background.Invalidate();
        }

        private void OnEnable() => InvalidateLayout();

        private void OnDisable() => OnPointerExit(null);

        private void OnDestroy()
        {
            if (label != null)
            {
                label.UnregisterDirtyVerticesCallback(InvalidateLayout);
                if (label.TryGetComponent(out CrtMeshEffect mesh)) mesh.BeforeBend -= Decorate;
            }
            if (background != null)
            {
                if (Application.isPlaying) Destroy(background.gameObject);
                else DestroyImmediate(background.gameObject);
            }
        }

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera) => clicked != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(label.rectTransform, screenPoint, eventCamera, out Vector2 point) && HitLink(point) >= 0;

        private int ProjectedLink(PointerEventData eventData, Camera eventCamera)
        {
            using (new CrtPointerProjection(eventData, screen))
                return RectTransformUtility.ScreenPointToLocalPointInRectangle(label.rectTransform, eventData.position, eventCamera, out Vector2 point) ? HitLink(point) : -1;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (clicked == null || eventData.button != PointerEventData.InputButton.Left) return;
            int hit = ProjectedLink(eventData, eventData.pressEventCamera);
            if (hit < 0) return;
            ObjectReferenceSpan span = spans[hit];
            clicked(span.Id, label.text.Substring(span.Start, span.Length));
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (clicked == null) return;
            hoverPointer = eventData;
            RefreshHover();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hoverPointer = null;
            SetHoveredLink(-1);
        }

        private void LateUpdate() => RefreshHover();

        private void RefreshHover()
        {
            if (hoverPointer != null) SetHoveredLink(ProjectedLink(hoverPointer, hoverPointer.enterEventCamera));
        }

        private void SetHoveredLink(int link)
        {
            if (hoveredLink == link) return;
            hoveredLink = link;
            if (background != null) background.Invalidate();
        }

        private int HitLink(Vector2 point)
        {
            if (spans.Length == 0) return -1;
            RefreshLayout();
            foreach (var link in links)
                if (link.block.Contains(point)) return link.link;
            return -1;
        }

        internal void RefreshLayout()
        {
            Vector2 size = label.rectTransform.rect.size;
            if (layoutValid && measuredSize == size) return;

            label.cachedTextGenerator.Populate(label.text, label.GetGenerationSettings(size));
            var layout = new TextRangeLayout(label);
            links.Clear();
            dialogue.Clear();
            examples.Clear();
            for (int i = 0; i < spans.Length; i++)
                foreach (Rect bounds in layout.Rects(spans[i].Start, spans[i].End))
                    links.Add((bounds, Padded(bounds, clicked == null ? 3f : 5f), i));
            foreach ((int start, int length) in dialogueRanges)
                dialogue.AddRange(layout.Rects(start, start + length));
            foreach ((int start, int length) in exampleRanges)
                examples.AddRange(layout.Rects(start, start + length));
            links.Sort((a, b) => b.glyphs.yMax.CompareTo(a.glyphs.yMax));
            dialogue.Sort((a, b) => b.yMax.CompareTo(a.yMax));
            examples.Sort((a, b) => b.yMax.CompareTo(a.yMax));
            measuredSize = size;
            layoutValid = true;
        }

        private static Rect Padded(Rect bounds, float horizontal) =>
            Rect.MinMaxRect(bounds.xMin - horizontal, bounds.yMin - 3f, bounds.xMax + horizontal, bounds.yMax + 3f);

        internal void DrawBlocks(VertexHelper mesh, Matrix4x4 placement)
        {
            RefreshLayout();
            foreach (Rect bounds in examples)
                TextBlockBackground.AddBlock(mesh, placement, Padded(bounds, 6f), ExampleBackground);
            foreach (var link in links)
                TextBlockBackground.AddBlock(mesh, placement, link.block, hoveredLink == link.link ? HoverBackground : LinkBackground);
        }

        private void Decorate(VertexHelper mesh)
        {
            if (!isActiveAndEnabled || mesh.currentVertCount == 0 || (spans.Length == 0 && dialogueRanges.Count == 0 && exampleRanges.Count == 0)) return;
            RefreshLayout();
            UIVertex vertex = default;
            for (int i = 0; i + 3 < mesh.currentVertCount; i += 4)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                Vector2 corner = vertex.position;
                mesh.PopulateUIVertex(ref vertex, i + 2);
                Vector2 center = (corner + (Vector2)vertex.position) * 0.5f;
                Color32 tint;
                if (IsLinkGlyph(center)) tint = LinkColor;
                else if (Contains(examples, center)) tint = ExampleColor;
                else if (Contains(dialogue, center)) tint = DialogueColor;
                else continue;

                for (int j = i; j < i + 4; j++)
                {
                    mesh.PopulateUIVertex(ref vertex, j);
                    tint.a = vertex.color.a;
                    vertex.color = tint;
                    mesh.SetUIVertex(vertex, j);
                }
            }
        }

        private bool IsLinkGlyph(Vector2 point)
        {
            foreach (var link in links)
            {
                if (point.y >= link.glyphs.yMax) break;
                if (link.glyphs.Contains(point)) return true;
            }
            return false;
        }

        private static bool Contains(List<Rect> ranges, Vector2 point)
        {
            foreach (Rect range in ranges)
            {
                if (point.y >= range.yMax) break;
                if (range.Contains(point)) return true;
            }
            return false;
        }
    }

    /// <summary>Maps plain-text ranges to same-line bounds in the generated text mesh.</summary>
    internal readonly struct TextRangeLayout
    {
        private readonly string text;
        private readonly IList<UICharInfo> characters;
        private readonly IList<UILineInfo> lines;
        private readonly IList<UIVertex> vertices;
        private readonly float scale;
        private readonly Vector2 offset;

        public TextRangeLayout(Text label)
        {
            text = label.text;
            TextGenerator generator = label.cachedTextGenerator;
            characters = generator.characters;
            lines = generator.lines;
            vertices = generator.verts;
            scale = 1f / label.pixelsPerUnit;
            Vector2 first = vertices.Count == 0 ? Vector2.zero : (Vector2)vertices[0].position * scale;
            offset = label.PixelAdjustPoint(first) - first;
        }

        public IEnumerable<Rect> Rects(int start, int end)
        {
            if (lines.Count == 0) yield break;
            end = Mathf.Min(end, text.Length, characters.Count);
            int line = 0;
            while (start < end)
            {
                while (line + 1 < lines.Count && lines[line + 1].startCharIdx <= start) line++;
                int stop = line + 1 < lines.Count ? Mathf.Min(end, lines[line + 1].startCharIdx) : end;
                int last = stop - 1;
                while (last >= start && (text[last] == '\r' || text[last] == '\n')) last--;
                if (last >= start) yield return Bounds(start, last, lines[line]);
                start = stop;
            }
        }

        private Rect Bounds(int start, int last, UILineInfo line)
        {
            float left = characters[start].cursorPos.x;
            float right = characters[last].cursorPos.x + characters[last].charWidth;
            float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
            for (int i = start; i <= last && i * 4 + 3 < vertices.Count; i++)
            {
                if (char.IsWhiteSpace(text[i])) continue;
                for (int j = i * 4; j < i * 4 + 4; j++)
                {
                    Vector3 position = vertices[j].position;
                    left = Mathf.Min(left, position.x); right = Mathf.Max(right, position.x);
                    bottom = Mathf.Min(bottom, position.y); top = Mathf.Max(top, position.y);
                }
            }
            if (bottom >= top) { bottom = line.topY - line.height; top = line.topY; }
            return Rect.MinMaxRect(left * scale + offset.x, bottom * scale + offset.y,
                Mathf.Max(left + 1f, right) * scale + offset.x, top * scale + offset.y);
        }
    }
}
