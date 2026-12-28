using System;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RecordingWaveform : MaskableGraphic, IPointerClickHandler, IPointerMoveHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private RecordingPlayback track;
        private CrtScreen screen;
        private Action<int> select;
        private int selected = -1, hover = -1;
        private float hoverFraction = -1;
        internal int HoveredIndex => hover;
        internal Action HoverChanged;

        internal void Bind(RecordingPlayback value, Action<int> onSelect)
        {
            track = value;
            if (screen == null) screen = GetComponentInParent<CrtScreen>(true);
            select = onSelect;
            selected = -1;
            // The live trace scrolls beneath the pointer even when the mouse is still.
            hover = hoverFraction < 0 || track == null ? -1 : track.IndexAt(hoverFraction * track.Duration);
            SetVerticesDirty();
        }

        internal void Highlight(int index)
        {
            selected = index;
            SetVerticesDirty();
        }

        private int Hit(PointerEventData data)
        {
            hoverFraction = -1;
            if (track == null) return -1;
            using (new CrtPointerProjection(data, screen))
            {
                Rect rect = rectTransform.rect;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position,
                    data.pressEventCamera ?? data.enterEventCamera, out Vector2 local) || !rect.Contains(local)) return -1;
                hoverFraction = (local.x - rect.xMin) / rect.width;
                return track.IndexAt(hoverFraction * track.Duration);
            }
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            int index = Hit(data);
            if (index >= 0) select?.Invoke(index);
        }

        public void OnPointerEnter(PointerEventData data) => OnPointerMove(data);

        public void OnPointerMove(PointerEventData data)
        {
            int index = Hit(data);
            if (hover == index) return;
            hover = index;
            SetVerticesDirty();
            HoverChanged?.Invoke();
        }

        public void OnPointerExit(PointerEventData data)
        {
            hoverFraction = -1; hover = -1; SetVerticesDirty();
            HoverChanged?.Invoke();
        }

        protected override void OnDisable()
        {
            hoverFraction = -1; hover = -1;
            base.OnDisable();
        }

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
            // The field receiver fits five minutes into a much narrower scope.
            float step = r.width < 400 ? 2 : 4;
            for (float x = step / 2; x < r.width; x += step)
            {
                double t = x / r.width * track.Duration;
                int index = track.IndexAt(t);
                float h = track.Lines[index].Peak(t) * (r.height - 24);
                if (h > 0) Bar(r.xMin + x - step / 4, r.center.y - h / 2, step * 0.625f, h, index == selected || index == hover
                    ? MonitorWidgets.Foreground : new Color(0.36f, 0.69f, 0.45f));
            }
            // Missing reception is a broken, dark track. Recorded silence keeps its baseline.
            for (int i = 0; i < track.Lines.Count; i++)
                if (track.Lines[i].SignalLost) Shade(i, new Color(0.016f, 0.039f, 0.032f));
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
