using System;
using System.Collections.Generic;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class EvidenceDiagram : MaskableGraphic, IPointerClickHandler, IPointerMoveHandler,
        IPointerExitHandler, IScrollHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private readonly List<Text> labels = new List<Text>();
        private EvidenceInspection view;
        private CrtScreen screen;
        private string hover;
        private Vector2 start;
        private bool dragging;
        internal Action<float, float> Pick;
        internal Action<int, int> Rotate;
        internal Action<string> Hover;

        protected override void OnDisable()
        {
            view = null;
            dragging = false;
            hover = null;
            base.OnDisable();
        }

        internal void Bind(EvidenceInspection inspection, Font font)
        {
            view = inspection;
            screen = GetComponentInParent<CrtScreen>(true);
            hover = null;
            dragging = false;
            int n = 0;
            foreach (var m in view.Drawing)
            {
                if (m.kind != FrameStroke.Text) continue;
                if (n == labels.Count)
                {
                    var t = MonitorWidgets.Label(transform, font, Vector2.zero, Vector2.one, "", 21);
                    t.alignment = TextAnchor.MiddleCenter;
                    t.resizeTextForBestFit = true; t.resizeTextMinSize = 11; t.resizeTextMaxSize = 24;
                    labels.Add(t);
                }
                Text label = labels[n++];
                label.enabled = true;
                label.rectTransform.anchoredPosition = new Vector2(m.x, -m.y);
                label.rectTransform.sizeDelta = new Vector2(m.w, m.h);
                label.color = m.faint ? Faint : MonitorWidgets.Foreground;
                label.text = m.text;
            }
            for (; n < labels.Count; n++) labels[n].enabled = false;
            SetVerticesDirty();
        }

        private static readonly Color Faint = new Color(0.27f, 0.57f, 0.38f);
        private static readonly Color Bright = new Color(0.53f, 0.96f, 0.66f);
        private static readonly Color Amber = new Color(1, 0.8f, 0.36f);

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (view == null) return;
            void Line(float x, float y, float u, float v, Color tint, float weight)
            {
                var a = new Vector2(x, -y);
                var b = new Vector2(u, -v);
                Vector2 offset = Vector2.Perpendicular(b - a).normalized * (weight * 0.5f);
                int i = mesh.currentVertCount;
                mesh.AddVert(a - offset, tint, Vector2.zero);
                mesh.AddVert(a + offset, tint, Vector2.zero);
                mesh.AddVert(b + offset, tint, Vector2.zero);
                mesh.AddVert(b - offset, tint, Vector2.zero);
                mesh.AddTriangle(i, i + 1, i + 2);
                mesh.AddTriangle(i, i + 2, i + 3);
            }
            const int w = InspectionDrawing.Width, h = InspectionDrawing.Height;
            for (int x = 45; x < w; x += 45) Line(x, 0, x, h, MonitorWidgets.ButtonColor, 1);
            for (int y = 45; y < h; y += 45) Line(0, y, w, y, MonitorWidgets.ButtonColor, 1);
            foreach (int x in new[] { 0, w })
                foreach (int y in new[] { 0, h })
                {
                    Line(x, y, x == 0 ? 26 : x-26, y, Faint, 3);
                    Line(x, y, x, y == 0 ? 26 : y-26, Faint, 3);
                }
            foreach (var m in view.Drawing)
                InspectionDrawing.Trace(m, (x, y, u, v) => Line(x, y, u, v, m.faint ? Faint : Bright, m.faint ? 1.6f : 2.5f));

            void Frame(string id, Color tint)
            {
                if (string.IsNullOrEmpty(id) || !view.Bounds(id, out int x, out int y, out int width, out int height)) return;
                Line(x, y, x + width, y, tint, 3); Line(x, y + height, x + width, y + height, tint, 3);
                Line(x, y, x, y + height, tint, 3); Line(x + width, y, x + width, y + height, tint, 3);
            }
            Frame(view.Selected, Amber);
            if (hover != view.Selected) Frame(hover, MonitorWidgets.Foreground);
        }

        private bool Point(PointerEventData data, out Vector2 point, bool outside = false, bool press = false)
        {
            using (new CrtPointerProjection(data, screen))
            {
                bool hit = RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, press ? data.pressPosition : data.position,
                    data.pressEventCamera ?? data.enterEventCamera, out var local);
                point = new Vector2(local.x, -local.y);
                return hit && view != null && (outside || rectTransform.rect.Contains(local));
            }
        }

        private void Highlight(string id)
        {
            if (id == hover) return;
            hover = id;
            Hover?.Invoke(view.Label(id));
            SetVerticesDirty();
        }

        public void OnPointerMove(PointerEventData data) =>
            Highlight(!dragging && Point(data, out var p) ? view.PartAt(p.x, p.y) : null);
        public void OnPointerExit(PointerEventData data) => Highlight(null);

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || data.dragging || !Point(data, out var p)) return;
            Pick?.Invoke(p.x, p.y);
            SetVerticesDirty();
        }

        public void OnScroll(PointerEventData data)
        {
            if (data.scrollDelta.y != 0 && Point(data, out _)) Rotate?.Invoke(data.scrollDelta.y > 0 ? 1 : -1, 0);
        }

        public void OnBeginDrag(PointerEventData data)
        {
            data.eligibleForClick = false;
            dragging = data.button == PointerEventData.InputButton.Left && Point(data, out start, press: true);
            Highlight(null);
        }

        public void OnDrag(PointerEventData data) { }

        public void OnEndDrag(PointerEventData data)
        {
            if (!dragging) return;
            dragging = false;
            if (!Point(data, out var end, true)) return;
            Vector2 d = end - start;
            if (Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)) < 22) return;
            if (view.Paper || Mathf.Abs(d.x) >= Mathf.Abs(d.y)) Rotate?.Invoke(d.x > 0 ? -1 : 1, 0);
            else Rotate?.Invoke(0, d.y > 0 ? 1 : -1);
        }
    }
}
