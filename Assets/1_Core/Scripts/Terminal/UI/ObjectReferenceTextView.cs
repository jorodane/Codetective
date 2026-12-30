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
        private readonly List<TextRangeBounds> examples = new List<TextRangeBounds>();
        private ObjectReferenceSpan[] spans = Array.Empty<ObjectReferenceSpan>();
        private IReadOnlyList<(int Start, int Length)> dialogueRanges = Array.Empty<(int, int)>();
        private IReadOnlyList<(int Start, int Length)> exampleRanges = Array.Empty<(int, int)>();
        private Action<string, string> clicked;
        private Text label;
        private CrtScreen screen;
        private TextBlockBackground background;
        private PointerEventData hoverPointer;
        private int hoveredLink = -1;
        private float highlight;
        private bool layoutValid;
        private Vector2 measuredSize;
        private string measuredText;
        private TextGenerator layoutGenerator;
        private int cursorIndex = -1;
        private Rect? cursorBounds;
        private Color? consoleTextColor;

        public IReadOnlyList<DisplayedObjectReference> DisplayedReferences => clicked == null || label == null ?
            Array.Empty<DisplayedObjectReference>() : DisplayedObjectReference.FromText(new ObjectReferenceText(label.text, spans));

        public IReadOnlyList<DisplayedObjectReference> VisibleDisplayedReferences
        {
            get
            {
                if (clicked == null || label == null || spans.Length == 0) return Array.Empty<DisplayedObjectReference>();
                RefreshLayout();
                Rect? visible = background?.VisibleAreaInLabel();
                if (!visible.HasValue) return DisplayedReferences;
                return links.Where(link => link.block.Overlaps(visible.Value))
                    .Select(link => spans[link.link]).Distinct()
                    .Select(span => new DisplayedObjectReference(span.Id, label.text.Substring(span.Start, span.Length))).Distinct().ToArray();
            }
        }

        internal void SetConsoleTextColor(Color? color)
        {
            if (consoleTextColor == color) return;
            consoleTextColor = color; label.SetVerticesDirty();
        }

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
            if (!dialogueRanges.SequenceEqual(content.Dialogue) || !exampleRanges.SequenceEqual(content.CommandExamples) || cursorIndex != content.CursorIndex)
            {
                dialogueRanges = content.Dialogue;
                exampleRanges = content.CommandExamples;
                cursorIndex = content.CursorIndex;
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
            bool hasBlocks = spans.Length > 0 || exampleRanges.Count > 0 || cursorIndex >= 0;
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
            (layoutGenerator as IDisposable)?.Dispose();
            layoutGenerator = null;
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
            if (background == null) return;
            if (link < 0 || !PresentationMotion.Enabled)
            {
                highlight = 1;
                background.Invalidate();
                return;
            }
            MotionCue.Play(background, .11f, t =>
            {
                if (background == null) return;
                highlight = 1 - .68f * PresentationMotion.Strength * (1 - PresentationMotion.Ease(t));
                background.Invalidate();
            });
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
            if (layoutValid && measuredSize == size && measuredText == label.text) return;

            links.Clear();
            dialogue.Clear();
            examples.Clear();
            cursorBounds = null;
            // Do not repopulate the Text's render/IME generator while another Graphic
            // is rebuilding or scrolling. The measurement has the very same settings.
            layoutGenerator ??= new TextGenerator();
            if (label.font != null && layoutGenerator.Populate(label.text, label.GetGenerationSettings(size)))
            {
                var layout = new TextRangeLayout(label, layoutGenerator);
                if (cursorIndex >= 0) cursorBounds = layout.CursorRect(cursorIndex, label.rectTransform.rect, label.fontSize);
                for (int i = 0; i < spans.Length; i++)
                    foreach (TextRangeBounds bounds in layout.Rects(spans[i].Start, spans[i].End))
                        links.Add((bounds.Glyphs, bounds.Padded(clicked == null ? 3f : 5f), i));
                foreach ((int start, int length) in dialogueRanges)
                    dialogue.AddRange(layout.Rects(start, start + length).Select(bounds => bounds.Glyphs));
                foreach ((int start, int length) in exampleRanges)
                    examples.AddRange(layout.Rects(start, start + length));
            }
            links.Sort((a, b) => b.glyphs.yMax.CompareTo(a.glyphs.yMax));
            dialogue.Sort((a, b) => b.yMax.CompareTo(a.yMax));
            examples.Sort((a, b) => b.Glyphs.yMax.CompareTo(a.Glyphs.yMax));
            measuredSize = size;
            measuredText = label.text;
            layoutValid = true;
        }

        internal void DrawBlocks(VertexHelper mesh, Matrix4x4 placement, Rect? visibleArea)
        {
            RefreshLayout();
            foreach (TextRangeBounds bounds in examples)
                TextBlockBackground.AddBlock(mesh, placement, bounds.Padded(6f), ExampleBackground, visibleArea);
            foreach (var link in links)
                TextBlockBackground.AddBlock(mesh, placement, link.block, hoveredLink == link.link ? Color.Lerp(LinkBackground, HoverBackground, highlight) : LinkBackground, visibleArea);
            if (cursorBounds.HasValue)
                TextBlockBackground.AddBlock(mesh, placement, cursorBounds.Value, consoleTextColor ?? (Color)DialogueColor, visibleArea);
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
                else if (IsExampleGlyph(center)) tint = consoleTextColor.HasValue ? (Color32)Color.Lerp(consoleTextColor.Value, Color.white, 0.35f) : ExampleColor;
                else if (Contains(dialogue, center)) tint = consoleTextColor.HasValue ? (Color32)Color.Lerp(consoleTextColor.Value, Color.white, 0.16f) : DialogueColor;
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

        private bool IsExampleGlyph(Vector2 point)
        {
            foreach (TextRangeBounds range in examples)
            {
                if (point.y >= range.Glyphs.yMax) break;
                if (range.Glyphs.Contains(point)) return true;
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

    internal readonly struct TextRangeBounds
    {
        public Rect Glyphs { get; }
        private readonly float bottomLimit, topLimit;

        internal TextRangeBounds(Rect glyphs, float bottomLimit, float topLimit)
        { Glyphs = glyphs; this.bottomLimit = bottomLimit; this.topLimit = topLimit; }

        // Preserve the padding without letting adjacent lines' blocks join.
        public Rect Padded(float horizontal) => Rect.MinMaxRect(Glyphs.xMin - horizontal,
            Mathf.Min(Glyphs.yMin, Mathf.Max(Glyphs.yMin - 3f, bottomLimit + 0.5f)),
            Glyphs.xMax + horizontal,
            Mathf.Max(Glyphs.yMax, Mathf.Min(Glyphs.yMax + 3f, topLimit - 0.5f)));
    }

    /// <summary>Character ranges use the generator's caret positions and line indices.
    /// Generated quads are matched spatially within that line: whitespace, line breaks
    /// and missing glyphs need not emit a quad for each UTF-16 character.</summary>
    internal sealed class TextRangeLayout
    {
        private readonly string text;
        private readonly IList<UICharInfo> characters;
        private readonly IList<UILineInfo> lines;
        private readonly List<Rect>[] glyphsByLine;
        private readonly int visibleCharacters;
        private readonly float scale;
        private readonly Vector2 offset;

        public TextRangeLayout(Text label, TextGenerator generator) : this(label.text, generator.characters,
            generator.lines, generator.verts, generator.characterCountVisible, 1f / label.pixelsPerUnit,
            PixelOffset(label, generator)) { }

        internal TextRangeLayout(string text, IList<UICharInfo> characters, IList<UILineInfo> lines,
            IList<UIVertex> vertices, int visibleCharacters, float scale, Vector2 offset)
        {
            this.text = text;
            this.characters = characters;
            this.lines = lines;
            this.visibleCharacters = Mathf.Min(visibleCharacters, text.Length, characters.Count);
            this.scale = scale;
            this.offset = offset;
            glyphsByLine = new List<Rect>[lines.Count];
            for (int i = 0; i < vertices.Count - 3; i += 4)
            {
                Vector3 first = vertices[i].position;
                float left = first.x, right = first.x, bottom = first.y, top = first.y;
                for (int j = 1; j < 4; j++)
                {
                    Vector3 point = vertices[i + j].position;
                    left = Mathf.Min(left, point.x); right = Mathf.Max(right, point.x);
                    bottom = Mathf.Min(bottom, point.y); top = Mathf.Max(top, point.y);
                }
                if (left >= right || bottom >= top) continue;
                int line = LineAt((bottom + top) * 0.5f);
                if (line >= 0)
                    (glyphsByLine[line] ??= new List<Rect>()).Add(Rect.MinMaxRect(left, bottom, right, top));
            }
        }

        private static Vector2 PixelOffset(Text label, TextGenerator generator)
        {
            Vector2 first = generator.verts.Count == 0 ? Vector2.zero : (Vector2)generator.verts[0].position / label.pixelsPerUnit;
            return label.PixelAdjustPoint(first) - first;
        }

        private int LineAt(float y)
        {
            int low = 0, high = lines.Count - 1, found = -1;
            while (low <= high)
            {
                int middle = low + (high - low) / 2;
                if (y <= lines[middle].topY) { found = middle; low = middle + 1; }
                else high = middle - 1;
            }
            return found >= 0 && y >= lines[found].topY - lines[found].height ? found : -1;
        }

        // Position the caret from the existing glyph advances. It is a graphic,
        // never an extra character fed into the generator or its wrapping rules.
        internal Rect CursorRect(int boundary, Rect area, float fontSize)
        {
            const float width = 3f;
            if (lines.Count == 0 || visibleCharacters == 0)
                return new Rect(area.xMin, area.yMax - fontSize, width, fontSize);
            boundary = Mathf.Clamp(boundary, 0, visibleCharacters);
            bool followsGlyph = boundary > 0 && text[boundary - 1] != '\n' && text[boundary - 1] != '\r';
            int position = followsGlyph ? boundary - 1 : Mathf.Min(boundary, visibleCharacters - 1);
            int line = 0;
            while (line + 1 < lines.Count && lines[line + 1].startCharIdx <= (followsGlyph ? position : boundary)) line++;
            UICharInfo character = characters[position];
            float x = !followsGlyph && boundary == visibleCharacters ? area.xMin :
                (character.cursorPos.x + (followsGlyph ? character.charWidth : 0f)) * scale + offset.x;
            float top = lines[line].topY * scale + offset.y;
            float lineHeight = lines[line].height * scale;
            float height = Mathf.Max(1f, lineHeight * 0.72f);
            x = Mathf.Clamp(x + 1f, area.xMin, Mathf.Max(area.xMin, area.xMax - width));
            return new Rect(x, top - (lineHeight + height) * 0.5f, width, height);
        }

        public IEnumerable<TextRangeBounds> Rects(int start, int end)
        {
            if (lines.Count == 0) yield break;
            start = Mathf.Max(0, start);
            end = Mathf.Min(end, visibleCharacters);
            int line = 0;
            while (start < end)
            {
                while (line + 1 < lines.Count && lines[line + 1].startCharIdx <= start) line++;
                int stop = line + 1 < lines.Count ? Mathf.Min(end, lines[line + 1].startCharIdx) : end;
                // A wrapped line may end in a non-rendering space or newline. It
                // must not contribute a cursor from the next line to this block.
                int first = start, last = stop - 1;
                while (first <= last && char.IsWhiteSpace(text[first])) first++;
                while (last >= first && char.IsWhiteSpace(text[last])) last--;
                if (first <= last && TryBounds(first, last, line, out TextRangeBounds bounds)) yield return bounds;
                start = stop;
            }
        }

        private bool TryBounds(int start, int last, int lineIndex, out TextRangeBounds result)
        {
            float left = float.PositiveInfinity, right = float.NegativeInfinity;
            for (int i = start; i <= last; i++)
            {
                if (text[i] == '\r' || text[i] == '\n') continue;
                UICharInfo position = characters[i];
                left = Mathf.Min(left, Mathf.Min(position.cursorPos.x, position.cursorPos.x + position.charWidth));
                right = Mathf.Max(right, Mathf.Max(position.cursorPos.x, position.cursorPos.x + position.charWidth));
            }

            result = default;
            if (left >= right || float.IsNaN(left) || float.IsNaN(right)) return false;
            UILineInfo line = lines[lineIndex];
            float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
            // Match against the unexpanded caret interval, never against a growing
            // rectangle. Otherwise an overhanging glyph could pull in its neighbours.
            float cursorLeft = left, cursorRight = right;
            if (glyphsByLine[lineIndex] is List<Rect> glyphs)
                foreach (Rect glyph in glyphs)
                {
                    if (glyph.center.x < cursorLeft || glyph.center.x >= cursorRight) continue;
                    left = Mathf.Min(left, glyph.xMin); right = Mathf.Max(right, glyph.xMax);
                    bottom = Mathf.Min(bottom, glyph.yMin); top = Mathf.Max(top, glyph.yMax);
                }

            if (bottom >= top)
            {
                bottom = line.topY - line.height;
                top = line.topY;
            }
            if (bottom >= top) return false;

            float bottomLimit = lineIndex + 1 < lines.Count ?
                (line.topY - line.height + lines[lineIndex + 1].topY) * 0.5f : float.NegativeInfinity;
            float topLimit = lineIndex > 0 ?
                (lines[lineIndex - 1].topY - lines[lineIndex - 1].height + line.topY) * 0.5f : float.PositiveInfinity;
            result = new TextRangeBounds(Rect.MinMaxRect(left * scale + offset.x, bottom * scale + offset.y,
                right * scale + offset.x, top * scale + offset.y), bottomLimit * scale + offset.y, topLimit * scale + offset.y);
            return true;
        }
    }
}
