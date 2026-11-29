using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Renders filled blocks behind a label inside the same mask and CRT surface.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TextBlockBackground : MaskableGraphic
    {
        private ObjectReferenceTextView view;
        private Text label;
        private Matrix4x4 previousPlacement;
        private bool dirty, labelVisible;

        internal static TextBlockBackground Attach(Text label, ObjectReferenceTextView view)
        {
            RectTransform rect = MonitorWidgets.Rect("TextBlockBackground", label.transform.parent, Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.SetSiblingIndex(label.transform.GetSiblingIndex());
            var background = rect.gameObject.AddComponent<TextBlockBackground>();
            background.label = label;
            background.view = view;
            background.raycastTarget = false;
            rect.gameObject.AddComponent<CrtMeshEffect>();
            return background;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            dirty = true;
            Canvas.preWillRenderCanvases += RefreshPlacement;
        }

        protected override void OnDisable()
        {
            Canvas.preWillRenderCanvases -= RefreshPlacement;
            base.OnDisable();
        }

        internal void Invalidate() => dirty = true;

        private Matrix4x4 LabelToBackground => rectTransform.worldToLocalMatrix * label.rectTransform.localToWorldMatrix;

        private void RefreshPlacement()
        {
            if (label == null || view == null) return;
            // ScrollRect moves the label but leaves this graphic in the viewport.
            Matrix4x4 placement = LabelToBackground;
            bool visible = label.isActiveAndEnabled && view.isActiveAndEnabled;
            if (!dirty && placement == previousPlacement && visible == labelVisible) return;
            dirty = false;
            previousPlacement = placement;
            labelVisible = visible;
            if (visible) view.RefreshLayout();
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (label != null && label.isActiveAndEnabled && view != null && view.isActiveAndEnabled) view.DrawBlocks(mesh, LabelToBackground);
        }

        internal static void AddBlock(VertexHelper mesh, Matrix4x4 placement, Rect bounds, Color color)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(placement.MultiplyPoint3x4(bounds.min), color, Vector2.zero);
            mesh.AddVert(placement.MultiplyPoint3x4(new Vector2(bounds.xMin, bounds.yMax)), color, Vector2.zero);
            mesh.AddVert(placement.MultiplyPoint3x4(bounds.max), color, Vector2.zero);
            mesh.AddVert(placement.MultiplyPoint3x4(new Vector2(bounds.xMax, bounds.yMin)), color, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first + 2, first + 3, first);
        }
    }
}
