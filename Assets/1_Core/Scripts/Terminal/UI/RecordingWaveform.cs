using System;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RecordingWaveform : MaskableGraphic, IPointerClickHandler, IPointerMoveHandler, IPointerExitHandler
    {
        private RecordingPlayback track;
        private CrtScreen screen;
        private Action<int> select;
        private int selected = -1, hover = -1;

        internal void Bind(RecordingPlayback value, Action<int> onSelect)
        {
            track = value;
            screen = GetComponentInParent<CrtScreen>();
            select = onSelect;
            selected = hover = -1;
            SetVerticesDirty();
        }

        internal void Highlight(int index)
        {
            selected = index;
            SetVerticesDirty();
        }

        private int Hit(PointerEventData data)
        {
            if (track == null) return -1;
            using (new CrtPointerProjection(data, screen))
            {
                Rect rect = rectTransform.rect;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position,
                    data.pressEventCamera ?? data.enterEventCamera, out Vector2 local) || !rect.Contains(local)) return -1;
                return track.IndexAt((local.x - rect.xMin) / rect.width * track.Duration);
            }
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            int index = Hit(data);
            if (index >= 0) select?.Invoke(index);
        }

        public void OnPointerMove(PointerEventData data)
        {
            int index = Hit(data);
            if (hover == index) return;
            hover = index;
            SetVerticesDirty();
        }

        public void OnPointerExit(PointerEventData data) { hover = -1; SetVerticesDirty(); }

        // The cursor is a separate image so the CRT only rebuilds the waveform on selection or hover.
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (track == null) return;
            Rect r = rectTransform.rect;
            void Bar(float x, float y, float w, float h, Color32 tint)
            {
                int i = mesh.currentVertCount;
                mesh.AddVert(new Vector2(x, y), tint, Vector2.zero);
                mesh.AddVert(new Vector2(x, y + h), tint, Vector2.zero);
                mesh.AddVert(new Vector2(x + w, y + h), tint, Vector2.zero);
                mesh.AddVert(new Vector2(x + w, y), tint, Vector2.zero);
                mesh.AddTriangle(i, i + 1, i + 2);
                mesh.AddTriangle(i + 2, i + 3, i);
            }
            float X(double time) => r.xMin + (float)(time / track.Duration) * r.width;
            void Shade(int index, Color shade)
            {
                RecordingLine line = track.Lines[index];
                Bar(X(line.Start), r.yMin, X(line.End) - X(line.Start), r.height, shade);
            }
            Bar(r.xMin, r.yMin, r.width, r.height, new Color(0.035f, 0.082f, 0.056f));
            if (selected >= 0) Shade(selected, MonitorWidgets.SelectedButtonColor);
            if (hover >= 0 && hover != selected) Shade(hover, MonitorWidgets.ButtonColor);
            var grid = new Color(0.23f, 0.43f, 0.28f);
            for (int i = 1; i < 40; i++)
            {
                float h = i % 4 == 0 ? 9 : 4;
                Bar(r.xMin + r.width * i / 40, r.yMin, 1, h, grid);
            }
            Bar(r.xMin, r.center.y - 1, r.width, 2, grid);
            for (float x = 2; x < r.width; x += 4)
            {
                double t = x / r.width * track.Duration;
                int index = track.IndexAt(t);
                float h = track.Lines[index].Peak(t) * (r.height - 24);
                if (h > 0) Bar(r.xMin + x - 1, r.center.y - h / 2, 2.5f, h, index == selected || index == hover
                    ? MonitorWidgets.Foreground : new Color(0.36f, 0.69f, 0.45f));
            }
            // The operator can trace a label back through the tape without visiting every interval.
            if (selected >= 0 && !string.IsNullOrEmpty(track.Current.Alias))
                foreach (RecordingLine line in track.Lines)
                    if (line.Alias == track.Current.Alias)
                        Bar(X(line.Start), r.yMax - 5, X(line.End) - X(line.Start), 5, MonitorWidgets.Foreground);
            float previous = r.xMin;
            for (int i = 1; i < track.Lines.Count; i++)
            {
                float x = X(track.Lines[i].Start);
                if (x - previous < 3) continue;
                Bar(x - 1, r.yMin, 2, r.height, grid);
                previous = x;
            }
        }
    }
}
