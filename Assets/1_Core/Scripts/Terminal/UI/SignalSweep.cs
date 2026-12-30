using Codetective.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    // Draw a leading line and a dim phosphor trail on the original CRT surface.
    // No changes to the control's layout, glyph positions or hit geometry.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class SignalSweep : MaskableGraphic
    {
        private float progress = 1;
        private bool down;

        internal static void Run(Transform surface, float duration = .18f, bool vertical = false, bool amber = false)
        {
            if (!PresentationMotion.Enabled || surface == null || !surface.gameObject.activeInHierarchy) return;
            const string traceName = "SignalTrace";
            var rect = surface.Find(traceName) as RectTransform;
            SignalSweep trace;
            if (rect == null)
            {
                rect = MonitorWidgets.Rect(traceName, surface, Vector2.zero, Vector2.zero);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                trace = rect.gameObject.AddComponent<SignalSweep>();
                trace.raycastTarget = false;
                rect.gameObject.AddComponent<CrtMeshEffect>();
            }
            else trace = rect.GetComponent<SignalSweep>();
            rect.SetAsLastSibling();
            trace.down = vertical;
            trace.color = amber ? ConsoleSurface.Amber : ConsoleSurface.Mint;
            MotionCue.Play(trace, duration, trace.Draw);
        }

        private void Draw(float t)
        {
            if (this == null) return;
            progress = t;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (progress >= 1) return;
            Rect r = rectTransform.rect;
            float length = down ? r.height : r.width;
            if (length <= 0) return;
            float extent = Mathf.Min(length * .32f, 76);
            float edge = (length + extent) * progress;
            float power = PresentationMotion.Strength * PresentationMotion.Pulse(progress);
            void Band(float start, float end, float tail, float lead)
            {
                if (start >= length || end <= 0) return;
                float a = Mathf.Max(0, start), b = Mathf.Min(length, end);
                Color from = color, to = color;
                from.a = power * Mathf.Lerp(tail, lead, Mathf.InverseLerp(start, end, a));
                to.a = power * Mathf.Lerp(tail, lead, Mathf.InverseLerp(start, end, b));
                int i = mesh.currentVertCount;
                mesh.AddVert(down ? new Vector2(r.xMin, r.yMax - a) : new Vector2(r.xMin + a, r.yMin), from, Vector2.zero);
                mesh.AddVert(down ? new Vector2(r.xMax, r.yMax - a) : new Vector2(r.xMin + a, r.yMax), from, Vector2.zero);
                mesh.AddVert(down ? new Vector2(r.xMax, r.yMax - b) : new Vector2(r.xMin + b, r.yMax), to, Vector2.zero);
                mesh.AddVert(down ? new Vector2(r.xMin, r.yMax - b) : new Vector2(r.xMin + b, r.yMin), to, Vector2.zero);
                mesh.AddTriangle(i, i + 1, i + 2);
                mesh.AddTriangle(i, i + 2, i + 3);
            }
            Band(edge - extent, edge, 0, .15f);
            Band(edge, edge + 2, .38f, .13f);
        }
    }
}
